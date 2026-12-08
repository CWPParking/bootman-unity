using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Bootman.Backend;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.Networking;

namespace Bootman.Game
{
    /// <summary>UnityWebRequest transport (native and WebGL). Status 0 = never reached a server.</summary>
    public sealed class UnityWebRequestTransport : IHttpTransport
    {
        public Task<HttpReply> Post(string url, string body, string contentType, IDictionary<string, string> headers)
        {
            var tcs = new TaskCompletionSource<HttpReply>();
            var req = new UnityWebRequest(url, "POST") { uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body ?? "")), downloadHandler = new DownloadHandlerBuffer(), timeout = 20 };
            req.SetRequestHeader("Content-Type", contentType);
            if (headers != null) foreach (var h in headers) req.SetRequestHeader(h.Key, h.Value);
            req.SendWebRequest().completed += _ =>
            {
                bool reached = req.result != UnityWebRequest.Result.ConnectionError;
                tcs.TrySetResult(new HttpReply { Status = reached ? (int)req.responseCode : 0, Body = req.downloadHandler?.text });
                req.Dispose();
            };
            return tcs.Task;
        }
    }

    public sealed class PlayerPrefsTokenStore : ITokenStore
    {
        const string Key = "bootman.auth.refresh";
        public string Load() => PlayerPrefs.GetString(Key, null);
        public void Save(string t) { PlayerPrefs.SetString(Key, t); PlayerPrefs.Save(); }
    }

    /// <summary>
    /// Chooses the backend from Resources/BootmanBackend.json (optional). Without that file the game is offline-only,
    /// which is the default: gameplay never needs live credentials. Example (emulators on this PC):
    /// {"mode":"emulator","host":"127.0.0.1"}  or for a dedicated Bootman Firebase project:
    /// {"mode":"project","projectId":"bootman-dev","apiKey":"&lt;web api key&gt;"}  (public identifiers only).
    /// </summary>
    public static class BackendServices
    {
        [Serializable] class Settings { public string mode = "offline", host = "127.0.0.1", projectId = "demo-bootman", apiKey = "", region = "us-central1"; }

        static IBackendService _backend;
        public static IBackendService Backend => _backend ??= Create();
        public static void Override(IBackendService b) => _backend = b; // tests

        static IBackendService Create()
        {
            var ta = Resources.Load<TextAsset>("BootmanBackend");
            var s = ta != null ? JsonUtility.FromJson<Settings>(ta.text) : new Settings();
            switch (s.mode)
            {
                case "emulator": return new FirebaseRestBackend(BackendConfig.Emulator(s.host, s.projectId), new UnityWebRequestTransport(), new PlayerPrefsTokenStore());
                case "project" when !string.IsNullOrEmpty(s.projectId) && !string.IsNullOrEmpty(s.apiKey):
                    return new FirebaseRestBackend(BackendConfig.Project(s.projectId, s.apiKey, s.region), new UnityWebRequestTransport(), new PlayerPrefsTokenStore());
                default: return new OfflineBackend();
            }
        }

        /// <summary>The patrol's save: always the local store first; the cloud copy follows when a backend is configured.</summary>
        public static ISaveStore CreateSaveStore() => Backend.Configured ? new CloudBackedSaveStore(new LocalSaveStore(), Backend) : (ISaveStore)new LocalSaveStore();
    }

    public enum CloudSyncState { Off, Idle, Uploading, Offline, Conflict, Error }

    /// <summary>
    /// Local-first save with a cloud copy. Every Save writes the device save immediately (gameplay never waits), then
    /// queues the latest state for upload. Uploads are compare-and-swap on the last known server revision with a stable
    /// operationId per queued state, so retries after a dropped connection never double-write. When offline it keeps the
    /// newest state and retries with backoff. A conflict (another device saved first) stops uploading and is reported
    /// for the player to resolve; the two saves are never merged.
    /// </summary>
    public sealed class CloudBackedSaveStore : ISaveStore
    {
        const string RevKey = "bootman.cloud.revision";
        readonly ISaveStore _local; readonly IBackendService _cloud;
        string _pendingPayload, _pendingOp; bool _busy; float _retryAt; int _failures;
        public CloudSyncState State { get; private set; } = CloudSyncState.Idle;
        public string Message { get; private set; }
        public long ServerRevision { get => long.TryParse(PlayerPrefs.GetString(RevKey, "0"), out var r) ? r : 0; private set { PlayerPrefs.SetString(RevKey, value.ToString()); PlayerPrefs.Save(); } }
        public static CloudBackedSaveStore Current { get; private set; }

        public CloudBackedSaveStore(ISaveStore local, IBackendService cloud)
        {
            _local = local; _cloud = cloud; Current = this;
            CloudSyncPump.Ensure();
        }

        public bool Exists => _local.Exists;
        public bool TryLoad(out GameState state, out string note) => _local.TryLoad(out state, out note);
        public void Delete() { _local.Delete(); _pendingPayload = null; }

        public void Save(GameState state)
        {
            _local.Save(state);
            var payload = JsonUtility.ToJson(state);
            if (payload == _pendingPayload) return;
            _pendingPayload = payload; _pendingOp = $"rev{state.Revision}-{Guid.NewGuid():N}".Substring(0, 40);
        }

        /// <summary>Called by CloudSyncPump on the main thread a few times a second.</summary>
        internal async void Pump(float now)
        {
            if (_busy || _pendingPayload == null || State == CloudSyncState.Conflict || now < _retryAt) return;
            _busy = true; State = CloudSyncState.Uploading;
            string payload = _pendingPayload, op = _pendingOp;
            try
            {
                if (!_cloud.SignedIn) { var who = await _cloud.SignInAnonymously(); if (!who.Ok) { Fail(who.Status, who.Message, now); return; } }
                var r = await _cloud.SaveGame(ServerRevision, op, payload);
                if (r.Ok)
                {
                    ServerRevision = r.Value.Revision; _failures = 0; State = CloudSyncState.Idle; Message = "Saved to the cloud."; _retryAt = now + 15f; // at most one upload per 15 s
                    if (_pendingOp == op) _pendingPayload = null; // a newer state queued meanwhile still uploads next
                }
                else if (r.Status == BackendStatus.Conflict) { State = CloudSyncState.Conflict; Message = "This save changed on another device. Choose which one to keep."; }
                else Fail(r.Status, r.Message, now);
            }
            finally { _busy = false; }
        }

        void Fail(BackendStatus s, string message, float now)
        {
            _failures++; _retryAt = now + Mathf.Min(120f, 5f * Mathf.Pow(2, Mathf.Min(_failures, 5)));
            State = s == BackendStatus.Offline ? CloudSyncState.Offline : CloudSyncState.Error; Message = message;
        }

        /// <summary>Reads the cloud save and validates it like a local one. Null state = none or unusable (see error).</summary>
        public async Task<(GameState state, long revision, string error)> FetchCloud()
        {
            if (!_cloud.SignedIn) { var who = await _cloud.SignInAnonymously(); if (!who.Ok) return (null, 0, who.Message); }
            var r = await _cloud.LoadGame();
            if (!r.Ok) return (null, 0, r.Message);
            if (!r.Value.Exists) return (null, 0, null);
            GameState s;
            try { s = JsonUtility.FromJson<GameState>(r.Value.StatePayload); } catch (Exception) { return (null, r.Value.Revision, "Cloud save is unreadable."); }
            var why = PatrolEngine.Validate(s);
            return why == null ? (s, r.Value.Revision, null) : (null, r.Value.Revision, "Cloud save failed checks (" + why + ").");
        }

        /// <summary>Player chose the cloud copy: it becomes the local save and the upload base; nothing is merged.</summary>
        public void AdoptCloud(GameState s, long revision)
        {
            _local.Save(s); ServerRevision = revision; _pendingPayload = null; State = CloudSyncState.Idle; _retryAt = 0; Message = "Cloud save restored.";
        }

        /// <summary>Player chose to keep this device's save: overwrite the cloud copy from the current server revision.</summary>
        public async Task<bool> ResolveKeepLocal()
        {
            var cloud = await _cloud.LoadGame(); if (!cloud.Ok) return false;
            ServerRevision = cloud.Value.Revision; State = CloudSyncState.Idle; _retryAt = 0; return true;
        }
    }

    /// <summary>Drives CloudBackedSaveStore uploads on the main thread (real time, so it keeps going during a pause).</summary>
    public sealed class CloudSyncPump : MonoBehaviour
    {
        static CloudSyncPump _instance;
        public static void Ensure()
        {
            if (_instance != null) return;
            var go = new GameObject("CloudSync") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go); _instance = go.AddComponent<CloudSyncPump>();
        }
        float _next;
        void Update()
        {
            if (Time.unscaledTime < _next) return; _next = Time.unscaledTime + .5f;
            CloudBackedSaveStore.Current?.Pump(Time.unscaledTime);
        }
    }

    /// <summary>
    /// Player-facing cloud save choices on the patrol HUD: offer to restore a cloud save on a device with no local save,
    /// and ask which copy to keep when another device saved first (conflict). Never merges two wallets.
    /// </summary>
    public sealed class CloudSaveUi : MonoBehaviour
    {
        Hud _hud; CloudBackedSaveStore _store; Action<GameState> _apply; bool _asked;

        public static CloudSaveUi Attach(GameObject host, Hud hud, CloudBackedSaveStore store, Action<GameState> apply)
        {
            var ui = host.AddComponent<CloudSaveUi>(); ui._hud = hud; ui._store = store; ui._apply = apply; return ui;
        }

        /// <summary>Call once at start when the device has no local save.</summary>
        public async void OfferRestore()
        {
            var (state, rev, _) = await _store.FetchCloud();
            if (state == null || this == null) return;
            _hud.ShowOverlay("Cloud save found", $"Level {state.Level} · {Rules.FormatCredits(state.Credits)} credits · {state.Paid} paid collections. Continue that game on this device?",
                new SheetButton { Label = "RESTORE CLOUD SAVE", Style = ButtonStyle.Gold, OnClick = () => { _hud.HideOverlay(); _store.AdoptCloud(state, rev); _apply(state); } },
                new SheetButton { Label = "START FRESH HERE", Style = ButtonStyle.Secondary, OnClick = () => _hud.HideOverlay() });
        }

        void Update()
        {
            if (_store.State != CloudSyncState.Conflict) { _asked = false; return; }
            if (_asked || _hud.OverlayVisible) return;
            _asked = true; AskConflict();
        }

        async void AskConflict()
        {
            var (cloud, rev, error) = await _store.FetchCloud();
            if (this == null) return;
            string other = cloud != null ? $"Cloud copy: Level {cloud.Level}, {Rules.FormatCredits(cloud.Credits)} credits, {cloud.Paid} paid." : "The cloud copy can't be used" + (error != null ? $" ({error})" : "") + ".";
            _hud.ShowOverlay("Save changed on another device", other + " Which game do you want to keep? The other one is replaced.",
                new SheetButton { Label = "KEEP THIS DEVICE", Style = ButtonStyle.Gold, OnClick = async () => { _hud.HideOverlay(); await _store.ResolveKeepLocal(); } },
                cloud == null ? null : new SheetButton { Label = "USE CLOUD SAVE", Style = ButtonStyle.Secondary, OnClick = () => { _hud.HideOverlay(); _store.AdoptCloud(cloud, rev); _apply(cloud); } });
        }
    }
}
