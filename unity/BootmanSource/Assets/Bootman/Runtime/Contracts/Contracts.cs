using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bootman.Domain;

// Shared interfaces between the Bootman workstreams (core gameplay, mini games, Firebase, art/UI).
// Engine-free (no UnityEngine): implementations live in Bootman.Game or a feature assembly.
// Change these only through the integration lead; add new members rather than changing existing ones.
// Money is always integer tenths (300 = 30.0 shown, 75 = 7.5), as in Rules.FormatCredits.
namespace Bootman.Contracts
{
    // ------------------------------------------------------------------ saves

    /// <summary>Device save of the patrol state. Implementations must write atomically, keep a recovery copy and
    /// reject malformed/tampered data (PatrolEngine.Validate) rather than half-load it. Today: LocalSaveStore.</summary>
    public interface ISaveService
    {
        bool Exists { get; }
        bool TryLoad(out GameState state, out string note);
        void Save(GameState state);
        void Delete();
    }

    // ------------------------------------------------------------------ economy

    /// <summary>The single wallet. Every change carries an operationId; repeating an id is a no-op that returns the
    /// original outcome (idempotent grants, no double spending on retries). Rule changes still go through the domain
    /// engine first, then the save. Mini games never change parking money or jobs.</summary>
    public interface IEconomy
    {
        int Credits { get; }
        bool CanAfford(int tenths);
        /// <summary>Spends if affordable. False (and nothing changes) if not, or if the id was already used for a failed spend.</summary>
        bool TrySpend(int tenths, string operationId, string reason);
        /// <summary>Adds credits once per operationId (e.g. "grant:fast-pass:&lt;grantId&gt;"). Returns false on a repeat.</summary>
        bool Grant(int tenths, string operationId, string reason);
        event Action<int> CreditsChanged;
    }

    // ------------------------------------------------------------------ time and pause

    /// <summary>Simulation time for patrol systems. DeltaTime is 0 while paused, so timers, removal calls, arrivals and
    /// animations freeze. Mini games and UI must use real (unscaled) time instead.</summary>
    public interface IGameClock
    {
        float DeltaTime { get; }
        double SimulationSeconds { get; }
        bool Paused { get; }
    }

    /// <summary>Reference-counted pause. Each caller holds its own token; the patrol resumes only when every token is
    /// disposed. Today implemented with Time.timeScale = 0 (patrol code uses scaled time only).</summary>
    public interface IPauseService
    {
        bool IsPaused { get; }
        IDisposable Pause(string reason);
        event Action<bool> PausedChanged;
    }

    // ------------------------------------------------------------------ mini games

    public enum MiniGameOutcome { Finished, Abandoned }

    /// <summary>What a mini game hands back to the patrol. Score uses the web game's units (pong: 100 per cup, max 600).</summary>
    public sealed class MiniGameResult
    {
        public string GameId;            // "pong", "baseball", "hide", "fetch", "hotdog" (SideQuests.All ids)
        public MiniGameOutcome Outcome;  // Abandoned = left mid-round: nothing recorded
        public int Score;
        public int MaxScore;
        public string RulesId;           // e.g. PongGame.RulesId; records from other rules are not compared
        public bool NewBest;
        public string Summary;           // one line for a toast, e.g. "4 of 6 cups cleared"
    }

    /// <summary>Provided by the patrol to a running mini game.</summary>
    public interface IMiniGameHost
    {
        IPauseService Pause { get; }
        /// <summary>Per-game records kept by the host, apart from the patrol save (web key bootman-sidequests-v1).</summary>
        int BestScore(string gameId);
        int TimesPlayed(string gameId);
        /// <summary>Records a Finished round once (best + played) and returns true if it was a new best. Call when the
        /// round ends, before the results card, so replays record each round.</summary>
        bool Record(MiniGameResult result);
        /// <summary>Called exactly once when the player leaves. The host destroys the game and resumes the patrol.
        /// Leaving mid-round passes an Abandoned result, which is not recorded.</summary>
        void Exit(MiniGameResult result);
    }

    /// <summary>A self-contained mini game (scene root + its own camera, HUD and real-time loop).</summary>
    public interface IMiniGame
    {
        string Id { get; }
        void Begin(IMiniGameHost host);
    }

    // ------------------------------------------------------------------ backend (Firebase)

    public enum BackendStatus { Ok, Offline, NotSignedIn, Conflict, Rejected, Error }

    public sealed class BackendResult<T>
    {
        public BackendStatus Status; public T Value; public string Message;
        public bool Ok => Status == BackendStatus.Ok;
        public static BackendResult<T> Success(T v) => new BackendResult<T> { Status = BackendStatus.Ok, Value = v };
        public static BackendResult<T> Fail(BackendStatus s, string message) => new BackendResult<T> { Status = s, Message = message };
    }

    public sealed class CloudSave { public bool Exists; public long Revision; public int SchemaVersion; public string StatePayload; public string UpdatedAt; }
    public sealed class CloudSaveWrite { public long Revision; public bool Duplicate; public long ServerRevision; }
    public sealed class WelcomeSpinResult { public int Stage; public bool Duplicate; public bool HolidayCostume; public string FastPassGrantId; public int FastPassCredits; }
    public sealed class GrantClaim { public string GrantId; public bool AlreadyApplied; public int Credits; }
    public sealed class LeaderboardEntry { public string Name; public int Score; public bool You; }
    public sealed class CollectionReport { public int Accepted; public int Rejected; public int AcceptedPaid; public bool Duplicate; }

    /// <summary>
    /// Firebase services (Auth + callable Functions). The game must stay fully playable without it: every call
    /// returns Offline when no backend is configured or reachable, and nothing in gameplay waits on it.
    /// Server rules: saves are compare-and-swap on revision with operationId replay protection (Conflict is shown to the
    /// player, never auto-merged); grants are claimed once per grantId; the leaderboard is opt-in and its scores are
    /// "rate-limited client reports", not cheat-proof.
    /// </summary>
    public interface IBackendService
    {
        bool Configured { get; }
        bool SignedIn { get; }
        string PlayerId { get; }
        Task<BackendResult<string>> SignInAnonymously();
        Task<BackendResult<string>> SetNickname(string nickname);   // null/blank = "Anonymous Bootman"
        Task<BackendResult<CloudSave>> LoadGame(string slot = "main");
        Task<BackendResult<CloudSaveWrite>> SaveGame(long baseRevision, string operationId, string statePayload, string slot = "main");
        Task<BackendResult<WelcomeSpinResult>> WelcomeSpin(int spin);
        Task<BackendResult<GrantClaim>> ClaimGrant(string kind);   // "fast-pass" | "holiday-set"
        Task<BackendResult<bool>> JoinLeaderboard(string boardId = "career-paid");
        Task<BackendResult<bool>> LeaveLeaderboard(string boardId = "career-paid");
        Task<BackendResult<List<LeaderboardEntry>>> TopLeaderboard(int limit = 20, string boardId = "career-paid");
        Task<BackendResult<CollectionReport>> ReportCollections(int count, string reportId, bool demo = false);
    }
}
