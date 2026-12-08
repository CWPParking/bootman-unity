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
}
