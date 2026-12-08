using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bootman.Contracts;

namespace Bootman.Backend
{
    public sealed class HttpReply { public int Status; public string Body; }

    /// <summary>HTTP POST used by the backend. Unity: UnityWebRequest (works on native and WebGL). Tests: HttpClient.
    /// Status 0 means the request never reached a server (offline, DNS, timeout).</summary>
    public interface IHttpTransport
    {
        Task<HttpReply> Post(string url, string body, string contentType, IDictionary<string, string> headers);
    }

    /// <summary>Where the refresh token lives between launches (Unity: PlayerPrefs).</summary>
    public interface ITokenStore { string Load(); void Save(string refreshToken); }

    public sealed class MemoryTokenStore : ITokenStore { string _t; public string Load() => _t; public void Save(string t) => _t = t; }

    /// <summary>Which Firebase to talk to. Only public identifiers: a Web API key identifies the project and is not a
    /// secret, but nothing else (service accounts, payment keys) ever goes in the client.</summary>
    public sealed class BackendConfig
    {
        public string ProjectId, ApiKey, Region = "us-central1";
        public string AuthBase, TokenBase, FunctionsBase;

        /// <summary>Local Firebase emulators (project demo-bootman). Android emulators reach the host at 10.0.2.2.</summary>
        public static BackendConfig Emulator(string host = "127.0.0.1", string projectId = "demo-bootman") => new BackendConfig
        {
            ProjectId = projectId, ApiKey = "demo-key",
            AuthBase = $"http://{host}:9099/identitytoolkit.googleapis.com/v1",
            TokenBase = $"http://{host}:9099/securetoken.googleapis.com/v1",
            FunctionsBase = $"http://{host}:5001/{projectId}/us-central1"
        };

        /// <summary>A real Firebase project (dedicated Bootman dev/prod project, never CWP/ParkAI).</summary>
        public static BackendConfig Project(string projectId, string apiKey, string region = "us-central1") => new BackendConfig
        {
            ProjectId = projectId, ApiKey = apiKey, Region = region,
            AuthBase = "https://identitytoolkit.googleapis.com/v1",
            TokenBase = "https://securetoken.googleapis.com/v1",
            FunctionsBase = $"https://{region}-{projectId}.cloudfunctions.net"
        };
    }

    /// <summary>
    /// IBackendService over Firebase REST: Auth (anonymous sign-up + token refresh) and the callable Functions protocol
    /// ({"data": ...} in, {"result": ...} or {"error": {...}} out). One code path for Windows/Android/iOS/WebGL; no native
    /// SDK or .jslib bridge is needed. Never throws: failures come back as BackendStatus values, and an unconfigured or
    /// unreachable backend reports Offline so gameplay continues locally.
    /// </summary>
    public sealed class FirebaseRestBackend : IBackendService
    {
        readonly BackendConfig _cfg; readonly IHttpTransport _http; readonly ITokenStore _tokens; readonly Func<DateTime> _now;
        string _idToken; DateTime _idExpires; string _uid;

        public FirebaseRestBackend(BackendConfig cfg, IHttpTransport http, ITokenStore tokens = null, Func<DateTime> now = null)
        { _cfg = cfg; _http = http; _tokens = tokens ?? new MemoryTokenStore(); _now = now ?? (() => DateTime.UtcNow); }

        public bool Configured => _cfg != null && _http != null;
        public bool SignedIn => _uid != null;
        public string PlayerId => _uid;

        // ------------------------------------------------------------ auth

        public async Task<BackendResult<string>> SignInAnonymously()
        {
            if (!Configured) return BackendResult<string>.Fail(BackendStatus.Offline, "No backend configured.");
            var saved = _tokens.Load();
            if (!string.IsNullOrEmpty(saved))
            {
                var r = await Refresh(saved);
                if (r.Ok) return r;
                if (r.Status == BackendStatus.Offline) return r; // keep the identity; try again later
            }
            var reply = await Send($"{_cfg.AuthBase}/accounts:signUp?key={Uri.EscapeDataString(_cfg.ApiKey)}", MiniJson.Write(new Dictionary<string, object> { ["returnSecureToken"] = true }), "application/json", null);
            if (reply.Status == 0) return BackendResult<string>.Fail(BackendStatus.Offline, "Can't reach the sign-in service.");
            var o = Parse(reply.Body);
            if (reply.Status != 200 || MiniJson.S(o, "idToken") == null) return BackendResult<string>.Fail(BackendStatus.Error, ErrorMessage(o) ?? "Sign-in failed.");
            Accept(MiniJson.S(o, "idToken"), MiniJson.S(o, "refreshToken"), MiniJson.S(o, "localId"), MiniJson.S(o, "expiresIn"));
            return BackendResult<string>.Success(_uid);
        }

        async Task<BackendResult<string>> Refresh(string refreshToken)
        {
            var body = "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(refreshToken);
            var reply = await Send($"{_cfg.TokenBase}/token?key={Uri.EscapeDataString(_cfg.ApiKey)}", body, "application/x-www-form-urlencoded", null);
            if (reply.Status == 0) return BackendResult<string>.Fail(BackendStatus.Offline, "Can't reach the sign-in service.");
            var o = Parse(reply.Body);
            if (reply.Status != 200 || MiniJson.S(o, "id_token") == null) return BackendResult<string>.Fail(BackendStatus.NotSignedIn, ErrorMessage(o) ?? "Session expired.");
            Accept(MiniJson.S(o, "id_token"), MiniJson.S(o, "refresh_token"), MiniJson.S(o, "user_id"), MiniJson.S(o, "expires_in"));
            return BackendResult<string>.Success(_uid);
        }

        void Accept(string idToken, string refreshToken, string uid, string expiresIn)
        {
            _idToken = idToken; _uid = uid;
            _idExpires = _now().AddSeconds((int.TryParse(expiresIn, out var s) ? s : 3600) - 120);
            if (!string.IsNullOrEmpty(refreshToken)) _tokens.Save(refreshToken);
        }

        async Task<BackendStatus> EnsureToken()
        {
            if (!Configured) return BackendStatus.Offline;
            if (_idToken != null && _now() < _idExpires) return BackendStatus.Ok;
            var r = _idToken == null ? await SignInAnonymously() : await Refresh(_tokens.Load());
            return r.Status;
        }

        // ------------------------------------------------------------ callable functions

        async Task<BackendResult<Dictionary<string, object>>> Call(string name, Dictionary<string, object> data)
        {
            var st = await EnsureToken();
            if (st != BackendStatus.Ok) return BackendResult<Dictionary<string, object>>.Fail(st, st == BackendStatus.Offline ? "Offline." : "Not signed in.");
            var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + _idToken };
            var reply = await Send($"{_cfg.FunctionsBase}/{name}", MiniJson.Write(new Dictionary<string, object> { ["data"] = data }), "application/json", headers);
            if (reply.Status == 0) return BackendResult<Dictionary<string, object>>.Fail(BackendStatus.Offline, "Offline.");
            var o = Parse(reply.Body);
            if (reply.Status == 200 && o != null && o.ContainsKey("result")) return BackendResult<Dictionary<string, object>>.Success(o["result"] as Dictionary<string, object> ?? new Dictionary<string, object>());
            var err = MiniJson.Obj(o, "error"); var status = MiniJson.S(err, "status");
            var mapped = status == "UNAUTHENTICATED" ? BackendStatus.NotSignedIn : status == "INVALID_ARGUMENT" || status == "FAILED_PRECONDITION" || status == "NOT_FOUND" ? BackendStatus.Rejected : BackendStatus.Error;
            if (mapped == BackendStatus.NotSignedIn) _idToken = null;
            return BackendResult<Dictionary<string, object>>.Fail(mapped, MiniJson.S(err, "message") ?? $"HTTP {reply.Status}");
        }

        static BackendResult<T> Map<T>(BackendResult<Dictionary<string, object>> r, Func<Dictionary<string, object>, T> f) =>
            r.Ok ? BackendResult<T>.Success(f(r.Value)) : BackendResult<T>.Fail(r.Status, r.Message);

        public async Task<BackendResult<string>> SetNickname(string nickname) =>
            Map(await Call("setNickname", new Dictionary<string, object> { ["nickname"] = nickname }), o => MiniJson.S(o, "displayName"));

        public async Task<BackendResult<CloudSave>> LoadGame(string slot = "main") =>
            Map(await Call("loadGame", new Dictionary<string, object> { ["slot"] = slot }), o => new CloudSave
            {
                Exists = MiniJson.B(o, "exists"), Revision = MiniJson.L(o, "revision"), SchemaVersion = (int)MiniJson.L(o, "schemaVersion"),
                StatePayload = MiniJson.S(o, "statePayload"), UpdatedAt = MiniJson.S(o, "updatedAt")
            });

        public async Task<BackendResult<CloudSaveWrite>> SaveGame(long baseRevision, string operationId, string statePayload, string slot = "main")
        {
            var r = await Call("saveGame", new Dictionary<string, object>
            {
                ["slot"] = slot, ["baseRevision"] = baseRevision, ["operationId"] = operationId, ["schemaVersion"] = Bootman.Domain.Rules.SaveSchema,
                ["simulationVersion"] = Bootman.Domain.Rules.Version, ["statePayload"] = statePayload
            });
            if (!r.Ok) return BackendResult<CloudSaveWrite>.Fail(r.Status, r.Message);
            var w = new CloudSaveWrite { Revision = MiniJson.L(r.Value, "revision"), Duplicate = MiniJson.B(r.Value, "duplicate"), ServerRevision = MiniJson.L(r.Value, "serverRevision") };
            if (MiniJson.B(r.Value, "conflict")) return new BackendResult<CloudSaveWrite> { Status = BackendStatus.Conflict, Value = w, Message = "The cloud save changed on another device." };
            return BackendResult<CloudSaveWrite>.Success(w);
        }

        public async Task<BackendResult<WelcomeSpinResult>> WelcomeSpin(int spin) =>
            Map(await Call("welcomeSpin", new Dictionary<string, object> { ["spin"] = spin }), o =>
            {
                var fp = MiniJson.Obj(o, "fastPass");
                return new WelcomeSpinResult { Stage = (int)MiniJson.L(o, "stage"), Duplicate = MiniJson.B(o, "duplicate"), HolidayCostume = MiniJson.B(o, "holidayCostume"), FastPassGrantId = MiniJson.S(fp, "grantId"), FastPassCredits = (int)MiniJson.L(fp, "credits") };
            });

        public async Task<BackendResult<GrantClaim>> ClaimGrant(string kind) =>
            Map(await Call("claimGrant", new Dictionary<string, object> { ["kind"] = kind }), o => new GrantClaim { GrantId = MiniJson.S(o, "grantId"), AlreadyApplied = MiniJson.B(o, "alreadyApplied"), Credits = (int)MiniJson.L(o, "credits") });

        public async Task<BackendResult<bool>> JoinLeaderboard(string boardId = "career-paid") =>
            Map(await Call("joinLeaderboard", new Dictionary<string, object> { ["boardId"] = boardId }), o => MiniJson.B(o, "ok"));

        public async Task<BackendResult<bool>> LeaveLeaderboard(string boardId = "career-paid") =>
            Map(await Call("leaveLeaderboard", new Dictionary<string, object> { ["boardId"] = boardId }), o => MiniJson.B(o, "ok"));

        public async Task<BackendResult<List<LeaderboardEntry>>> TopLeaderboard(int limit = 20, string boardId = "career-paid") =>
            Map(await Call("topLeaderboard", new Dictionary<string, object> { ["boardId"] = boardId, ["limit"] = limit }), o =>
            {
                var list = new List<LeaderboardEntry>();
                if (o.TryGetValue("entries", out var e) && e is List<object> arr)
                    foreach (var x in arr) if (x is Dictionary<string, object> d) list.Add(new LeaderboardEntry { Name = MiniJson.S(d, "name"), Score = (int)MiniJson.L(d, "score"), You = MiniJson.B(d, "you") });
                return list;
            });

        public async Task<BackendResult<CollectionReport>> ReportCollections(int count, string reportId, bool demo = false) =>
            Map(await Call("reportCollections", new Dictionary<string, object> { ["count"] = count, ["reportId"] = reportId, ["demo"] = demo }), o => new CollectionReport
            { Accepted = (int)MiniJson.L(o, "accepted"), Rejected = (int)MiniJson.L(o, "rejected"), AcceptedPaid = (int)MiniJson.L(o, "acceptedPaid"), Duplicate = MiniJson.B(o, "duplicate") });

        // ------------------------------------------------------------ helpers

        async Task<HttpReply> Send(string url, string body, string contentType, IDictionary<string, string> headers)
        {
            try { return await _http.Post(url, body, contentType, headers) ?? new HttpReply(); }
            catch (Exception) { return new HttpReply { Status = 0 }; }
        }

        static Dictionary<string, object> Parse(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try { return MiniJson.Read(body) as Dictionary<string, object>; } catch (FormatException) { return null; }
        }

        static string ErrorMessage(Dictionary<string, object> o) => MiniJson.S(MiniJson.Obj(o, "error"), "message");
    }

    /// <summary>Used when no Firebase is configured: every call reports Offline and the game stays local-only.</summary>
    public sealed class OfflineBackend : IBackendService
    {
        public bool Configured => false; public bool SignedIn => false; public string PlayerId => null;
        static Task<BackendResult<T>> Off<T>() => Task.FromResult(BackendResult<T>.Fail(BackendStatus.Offline, "Playing offline: no backend configured."));
        public Task<BackendResult<string>> SignInAnonymously() => Off<string>();
        public Task<BackendResult<string>> SetNickname(string nickname) => Off<string>();
        public Task<BackendResult<CloudSave>> LoadGame(string slot = "main") => Off<CloudSave>();
        public Task<BackendResult<CloudSaveWrite>> SaveGame(long baseRevision, string operationId, string statePayload, string slot = "main") => Off<CloudSaveWrite>();
        public Task<BackendResult<WelcomeSpinResult>> WelcomeSpin(int spin) => Off<WelcomeSpinResult>();
        public Task<BackendResult<GrantClaim>> ClaimGrant(string kind) => Off<GrantClaim>();
        public Task<BackendResult<bool>> JoinLeaderboard(string boardId = "career-paid") => Off<bool>();
        public Task<BackendResult<bool>> LeaveLeaderboard(string boardId = "career-paid") => Off<bool>();
        public Task<BackendResult<List<LeaderboardEntry>>> TopLeaderboard(int limit = 20, string boardId = "career-paid") => Off<List<LeaderboardEntry>>();
        public Task<BackendResult<CollectionReport>> ReportCollections(int count, string reportId, bool demo = false) => Off<CollectionReport>();
    }
}
