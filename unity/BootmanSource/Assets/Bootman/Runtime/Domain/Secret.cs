using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    [Serializable] public class SecretScene { public bool Present; public string Kind = ""; public string Stage = ""; public float Elapsed; }
    [Serializable] public class SecretDeparture { public string SlotId; public int Serial; }

    [Serializable]
    public class SecretState
    {
        public string Camp = "logs";          // logs, pile, fire, seated, dancing, spent
        public int Taps; public float Cooldown, FireSeconds;
        public string Choice = "";            // "", yes, no
        public int Donated; public bool Departed; public int OtherBoots;
        public string Helper = "none";        // none, waiting, ready, guiding, done
        public SecretScene Scene = new SecretScene();
        public List<string> ReservedIds = new List<string>();
        public List<SecretDeparture> Departures = new List<SecretDeparture>(); // cars that drove off to make room for the limo
        public bool LimoCreated; public string LimoPhase = "none";
        public int FirstPaid, SecondPaid; public float ReturnSeconds; public bool MudTrack;
    }

    public sealed class SecretStep
    {
        public readonly string Id, Message, Speaker, Line; public const float Seconds = Secret.Delay;
        public SecretStep(string id, string message, string speaker = "", string line = "") { Id = id; Message = message; Speaker = speaker; Line = line; }
    }

    public struct SecretTap { public bool Accepted; public int Taps, Cooldown; public string Action; }

    /// <summary>
    /// The campfire secret and Brian's limousine, ported from reference-web/dist/secret.js (release 83).
    /// In the Rear lot, tapping the campsite three times (with a 10 s pause between rounds) stacks the logs, lights the
    /// fire, seats the campers and gets them dancing; the last round sends a camper and his dog over to ask for 15
    /// credits. If Bootman gives, then leaves the Rear lot, boots two cars elsewhere and comes back, the camper points
    /// out a black stretch limo across bays 17-19 (the cars there drive off first). Booting it brings Brian, who gives
    /// advice and 100 credits in coins; after Bootman collects the normal removal fee Brian drives off, and three
    /// minutes later returns with another 300 credits. Every step lasts 10 s and is reported by presentation or driven
    /// with Advance. All money is in tenths of a credit.
    /// </summary>
    public static class Secret
    {
        public const int Donation = 150, FirstGift = 1000, ReturnGift = 3000;
        public const float Delay = 10, ReturnDelay = 180;
        public const string LimoId = "secret-limo", Area = "service";
        public static readonly string[] LimoBays = { "service-17", "service-18", "service-19" };
        public static readonly string[] Camps = { "logs", "pile", "fire", "seated", "dancing", "spent" };
        public static readonly string[] Helpers = { "none", "waiting", "ready", "guiding", "done" };
        public static readonly string[] LimoPhases = { "none", "revealing", "parked", "intro", "removeReady", "exitPending", "exiting", "away", "returnPending", "returning", "done" };
        static readonly string[] ReservedPhases = { "revealing", "parked", "intro", "removeReady", "exitPending", "exiting" };
        public const string LimoName = "Black stretch limo", LimoPlate = "Kohutko Rules!", LimoReason = "Parked across three spaces";

        static SecretStep S(string id, string message, string speaker = "", string line = "") => new SecretStep(id, message, speaker, line);
        public static readonly Dictionary<string, SecretStep[]> Scenes = new Dictionary<string, SecretStep[]>
        {
            { "help", new[] { S("dogRun", "The dog runs toward the parking lot. A camper follows."), S("catch", "He catches his dog beside Bootman."), S("approach", "The man and his dog come over to Bootman."),
                S("ask", "The camper asks for 15 credits.", "Helpful Hippie", "Could you spare 15 credits to help me and my dog?"), S("blessing", "A kindness remembered.", "Helpful Hippie", "God bless the Bootman!"),
                S("leave", "He slowly walks away with his hands raised in prayer.") } },
            { "guide", new[] { S("clearing", "Three cars leave the lower-left bays before the limo arrives."), S("emerge", "A familiar face slowly emerges from the upper-right woods."), S("twirl", "The Helpful Hippie twirls in the middle of the lot."),
                S("limoArrive", "A black stretch limo parks across three empty spaces."), S("point", "He points out the limousine.", "Helpful Hippie", "Check this one!"), S("back", "He runs back to the campfire and his friends.") } },
            { "intro", new[] { S("arrive", "Brian arrives at his limousine."), S("hello", "Brian has a little advice for Bootman.", "Brian", "Hi there! My name is Brian."), S("advice", "Brian has a little advice for Bootman.", "Brian", "I have some advice to give you."),
                S("question", "Brian has a little advice for Bootman.", "Bootman", "Really! What is it?"), S("wisdom", "Brian has a little advice for Bootman.", "Brian", "You can't make money... sitting around playing games on your phone all day."),
                S("trunk", "Brian opens the limousine trunk."), S("gift", "A shower of gold coins! +100 credits.", "Brian", "A little something to keep your business moving!") } },
            { "departure", new[] { S("enter", "Brian climbs into the driver’s seat."), S("america", "The limo heads off across the grass.", "Brian", "AMERICA!") } },
            { "return", new[] { S("emerge", "Brian’s limousine emerges from the woods on the right."), S("park", "He parks beside your company hatchback."), S("trunk", "Brian opens his trunk again."),
                S("gift", "Brian’s back! Another 300 credits in gold coins."), S("spin", "The limo spins in the grass, leaving muddy circles."), S("exit", "Brian drives away. The tire tracks remain.") } },
        };

        static int Index(string kind, string stage) => Scenes.TryGetValue(kind ?? "", out var list) ? Array.FindIndex(list, p => p.Id == stage) : -1;

        /// <summary>Bays 17-19 while the limo is across them: nothing parks, arrives or is worked there.</summary>
        public static bool Reserved(GameState s, string id) { var x = s.Secret; return x.LimoCreated && x.ReservedIds.Contains(id) && Array.IndexOf(ReservedPhases, x.LimoPhase) >= 0; }
        /// <summary>A position ordinary rules must leave alone: a reserved bay, or the limo itself.</summary>
        public static bool Special(GameState s, string id) => id == LimoId || Reserved(s, id);
        public static bool CanInstallLimo(GameState s) => s.Secret.LimoPhase == "parked";
        public static bool CanCollectLimo(GameState s) => s.Secret.LimoPhase == "removeReady";

        /// <summary>Timers: tap cooldown, the fire catching (5 s), and Brian's three minutes away.</summary>
        internal static void Tick(GameState s, float seconds)
        {
            if (!s.Started || !(seconds > 0)) return; var x = s.Secret;
            if (x.Cooldown > 0) x.Cooldown = Math.Max(0, x.Cooldown - seconds);
            if (x.Camp == "fire") { x.FireSeconds = Math.Min(5, x.FireSeconds + seconds); if (x.FireSeconds >= 5) { x.Camp = "seated"; x.Taps = 0; x.Cooldown = Delay; s.Revision++; } }
            if (x.LimoPhase == "away" && x.ReturnSeconds > 0) { x.ReturnSeconds = Math.Max(0, x.ReturnSeconds - seconds); if (x.ReturnSeconds == 0) { x.LimoPhase = "returnPending"; s.Revision++; } }
        }

        /// <summary>The player taps the campsite beyond the Rear lot. Every third tap moves the camp on a step.</summary>
        public static SecretTap Tap(GameState s)
        {
            var x = s.Secret;
            if (!s.Started || s.Area != Area || x.Scene.Present) return new SecretTap();
            if (x.Cooldown > 0) return new SecretTap { Cooldown = (int)Math.Ceiling(x.Cooldown) };
            if (x.Camp != "logs" && x.Camp != "pile" && x.Camp != "seated" && x.Camp != "dancing") return new SecretTap();
            x.Taps++; s.Revision++; if (x.Taps < 3) return new SecretTap { Accepted = true, Taps = x.Taps };
            x.Taps = 0; x.Cooldown = Delay;
            if (x.Camp == "logs") x.Camp = "pile";
            else if (x.Camp == "pile") { x.Camp = "fire"; x.FireSeconds = 0; }
            else if (x.Camp == "seated") x.Camp = "dancing";
            else { x.Camp = "spent"; x.Scene = new SecretScene { Present = true, Kind = "help", Stage = "dogRun" }; }
            return new SecretTap { Accepted = true, Action = x.Camp };
        }

        internal static void OnVisit(GameState s, string from, string to)
        {
            var x = s.Secret; if (from == to || x.Helper != "waiting") return;
            if (from == Area) x.Departed = true;
            if (to == Area && x.Departed && x.OtherBoots >= 2) x.Helper = "ready";
        }
        internal static void RecordBoot(GameState s, string area) { var x = s.Secret; if (x.Helper == "waiting" && x.Departed && area != Area) x.OtherBoots++; }

        public static bool CanChoose(GameState s) { var e = s.Secret.Scene; return e.Present && e.Kind == "help" && e.Stage == "ask" && e.Elapsed >= Delay && s.Secret.Choice == ""; }

        public static bool ChooseDonation(GameState s, bool yes, string operationId = null)
        {
            var x = s.Secret; var e = x.Scene;
            if (!CanChoose(s) || yes && s.Credits < Donation || PatrolEngine.IsReplay(s, operationId)) return false;
            x.Choice = yes ? "yes" : "no"; if (yes) { s.Credits -= Donation; x.Donated = Donation; }
            e.Stage = yes ? "blessing" : "leave"; e.Elapsed = 0;
            PatrolEngine.Commit(s, operationId);
            return true;
        }

        public static bool CanRevealLimo(GameState s)
        {
            if (s.Area != Area || s.Secret.Helper != "ready") return false;
            var busy = new HashSet<string>(s.Community.Helpers.SelectMany(h => h.Targets.Select(t => t.SlotId)).Concat(s.RivalQueue.Select(e => e.TargetSlot)));
            if (s.Rookie.Pending.Present) busy.Add(s.Rookie.Pending.SlotId); if (s.Arrival.Active) busy.Add(s.Arrival.SlotId);
            return LimoBays.All(id => s.Job(id) is Job j && j.Status != JobStatus.Booted && !busy.Contains(id));
        }

        /// <summary>Starts (or returns) the secret scene due in the Rear lot. selectedId is the car the player has selected:
        /// Brian only walks up when the booted limo is selected and its call is due.</summary>
        public static SecretScene Begin(GameState s, string selectedId = null)
        {
            var x = s.Secret; if (s.Area != Area) return null; if (x.Scene.Present) return x.Scene;
            string kind = null; var limo = s.Job(LimoId);
            if (CanRevealLimo(s)) { kind = "guide"; x.ReservedIds = LimoBays.ToList(); x.Helper = "guiding"; x.LimoPhase = "revealing"; }
            else if (x.LimoPhase == "parked" && selectedId == LimoId && limo != null && limo.Status == JobStatus.Booted && limo.Wait <= 0) { kind = "intro"; x.LimoPhase = "intro"; }
            else if (x.LimoPhase == "exitPending") { kind = "departure"; x.LimoPhase = "exiting"; }
            else if (x.LimoPhase == "returnPending") { kind = "return"; x.LimoPhase = "returning"; }
            if (kind == null) return null;
            x.Scene = new SecretScene { Present = true, Kind = kind, Stage = Scenes[kind][0].Id }; s.Revision++;
            return x.Scene;
        }

        static void ClearLimoBays(GameState s)
        {
            var x = s.Secret; if (x.LimoCreated) return;
            foreach (var id in x.ReservedIds)
            {
                var j = s.Job(id);
                if (j.Status == JobStatus.Parked) { x.Departures.Add(new SecretDeparture { SlotId = id, Serial = j.Vehicle.Serial }); j.Status = JobStatus.Vacant; j.Inspected = false; j.Wait = 0; j.VacantVisits = 2; j.Customer = new Customer(); }
            }
            var limo = s.Job(LimoId);
            limo.Status = JobStatus.Parked; limo.Inspected = false; limo.Wait = 0; limo.VacantVisits = 0; limo.Customer = new Customer();
            limo.Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = "double", ColorIndex = VehicleLooks.Black, Type = "limo" };
            x.LimoCreated = true;
        }

        /// <summary>Presentation reports scene progress: more time in this step, or the next step once this one has run its
        /// 10 seconds. The "ask" step only ends through ChooseDonation. Coins are paid out as the gift step plays.</summary>
        public static bool Checkpoint(GameState s, string stage, float elapsed)
        {
            var x = s.Secret; var e = x.Scene; if (!e.Present || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0) return false;
            int old = Index(e.Kind, e.Stage), next = Index(e.Kind, stage);
            if (next < old || next > old + 1 || next < 0 || next == old && elapsed < e.Elapsed || next > old && e.Elapsed < Delay || e.Kind == "help" && e.Stage == "ask" && next != old) return false;
            if (e.Kind == "guide" && stage != "clearing" && !x.LimoCreated && x.ReservedIds.Any(id => s.Job(id).Status == JobStatus.Booted)) return false; // never displace a waiting job
            e.Stage = stage; e.Elapsed = Math.Min(Delay, elapsed); s.Revision++;
            if (stage == "gift" && (e.Kind == "intro" || e.Kind == "return")) AwardGift(s, e.Kind, e.Elapsed / Delay);
            if (e.Kind == "guide" && stage != "clearing") ClearLimoBays(s);
            if (e.Kind == "return" && stage == "spin" && e.Elapsed > 0) x.MudTrack = true;
            return true;
        }

        /// <summary>Drives the current scene by game time: moves to the next step after 10 s and finishes after the last.</summary>
        public static SecretScene Advance(GameState s, float seconds)
        {
            var x = s.Secret; var e = x.Scene; if (!e.Present) return null;
            Checkpoint(s, e.Stage, e.Elapsed + (float.IsNaN(seconds) || float.IsInfinity(seconds) ? 0 : Math.Max(0, seconds)));
            if (e.Elapsed >= Delay && !(e.Kind == "help" && e.Stage == "ask"))
            {
                var list = Scenes[e.Kind]; int i = Index(e.Kind, e.Stage);
                if (i + 1 < list.Length) Checkpoint(s, list[i + 1].Id, 0); else Finish(s);
            }
            return x.Scene.Present ? x.Scene : null;
        }

        static int AwardGift(GameState s, string kind, float progress)
        {
            var x = s.Secret; bool first = kind == "intro"; int total = first ? FirstGift : ReturnGift, have = first ? x.FirstPaid : x.SecondPaid;
            int target = Math.Min(total, Math.Max(0, (int)Math.Floor(total * (double)progress))), delta = Math.Max(0, target - have);
            if (first) x.FirstPaid += delta; else x.SecondPaid += delta; s.Credits += delta; return delta;
        }

        public static bool Finish(GameState s)
        {
            var x = s.Secret; var e = x.Scene; if (!e.Present) return false; var list = Scenes[e.Kind];
            if (e.Stage != list[list.Length - 1].Id || e.Elapsed < Delay) return false;
            if (e.Kind == "help") x.Helper = x.Choice == "yes" ? "waiting" : "none";
            if (e.Kind == "guide") { x.Helper = "done"; x.LimoPhase = "parked"; }
            if (e.Kind == "intro") { AwardGift(s, "intro", 1); x.LimoPhase = "removeReady"; }
            if (e.Kind == "departure") { x.LimoPhase = "away"; x.ReturnSeconds = ReturnDelay; }
            if (e.Kind == "return") { AwardGift(s, "return", 1); x.LimoPhase = "done"; x.MudTrack = true; }
            x.Scene = new SecretScene(); s.Revision++; return true;
        }

        internal static void LimoCollected(GameState s) { if (s.Secret.LimoPhase == "removeReady") s.Secret.LimoPhase = "exitPending"; }

        internal static string Validate(GameState s)
        {
            var x = s.Secret; if (x == null || x.Scene == null || x.ReservedIds == null || x.Departures == null) return "secret";
            if (Array.IndexOf(Camps, x.Camp) < 0 || x.Taps < 0 || x.Taps > 2 || !(x.Cooldown >= 0 && x.Cooldown <= Delay) || !(x.FireSeconds >= 0 && x.FireSeconds <= 5)) return "secret camp";
            if (x.Choice != "" && x.Choice != "yes" && x.Choice != "no" || x.Donated != (x.Choice == "yes" ? Donation : 0) || x.OtherBoots < 0 || Array.IndexOf(Helpers, x.Helper) < 0) return "secret helper";
            if (Array.IndexOf(LimoPhases, x.LimoPhase) < 0 || x.FirstPaid < 0 || x.FirstPaid > FirstGift || x.SecondPaid < 0 || x.SecondPaid > ReturnGift || !(x.ReturnSeconds >= 0 && x.ReturnSeconds <= ReturnDelay)) return "secret limo";
            if (x.ReservedIds.Count != 0 && !x.ReservedIds.SequenceEqual(LimoBays)) return "secret bays";
            var ids = new HashSet<string>();
            foreach (var d in x.Departures) if (d == null || Array.IndexOf(LimoBays, d.SlotId) < 0 || !ids.Add(d.SlotId) || d.Serial < 1 || d.Serial >= s.NextSerial) return "secret departures";
            var e = x.Scene;
            if (e.Present && (Index(e.Kind, e.Stage) < 0 || !(e.Elapsed >= 0 && e.Elapsed <= Delay))) return "secret scene";
            if (x.Choice != "" && x.Camp != "spent" || e.Present && e.Kind == "help" && x.Camp != "spent") return "secret camp";
            if (x.Helper != "none" && x.Choice != "yes") return "secret helper";
            if ((x.Helper == "ready" || x.Helper == "guiding" || x.Helper == "done") && (!x.Departed || x.OtherBoots < 2)) return "secret helper";
            if ((x.LimoCreated || x.FirstPaid > 0 || x.SecondPaid > 0 || x.MudTrack) && x.Choice != "yes") return "secret limo";
            var limo = s.Job(LimoId); if (limo == null) return "secret limo";
            if (!x.LimoCreated && (limo.Status != JobStatus.Vacant || x.LimoPhase != "none" && x.LimoPhase != "revealing" || x.Departures.Count > 0)) return "secret limo";
            if (x.LimoCreated && (x.ReservedIds.Count != 3 || x.LimoPhase == "none" || x.Helper != "guiding" && x.Helper != "done")) return "secret limo";
            if (x.LimoPhase != "none" && x.LimoPhase != "revealing" && x.Helper != "done" || x.LimoPhase == "revealing" && x.Helper != "guiding") return "secret limo";
            if (x.FirstPaid > 0 && !x.LimoCreated || x.SecondPaid > 0 && x.FirstPaid != FirstGift) return "secret gift";
            int phase = Array.IndexOf(LimoPhases, x.LimoPhase);
            if (phase >= Array.IndexOf(LimoPhases, "removeReady") && x.FirstPaid != FirstGift || x.LimoPhase == "done" && x.SecondPaid != ReturnGift) return "secret gift";
            if (x.FirstPaid > 0 && phase < Array.IndexOf(LimoPhases, "intro") || x.SecondPaid > 0 && phase < Array.IndexOf(LimoPhases, "returning")) return "secret gift";
            // The limo is booted only between "parked" and its collection; once Brian may leave it is gone.
            if (limo.Status == JobStatus.Booted && (phase < Array.IndexOf(LimoPhases, "parked") || phase > Array.IndexOf(LimoPhases, "removeReady"))) return "secret limo job";
            if (limo.Status == JobStatus.Parked && (phase < Array.IndexOf(LimoPhases, "revealing") || phase > Array.IndexOf(LimoPhases, "parked"))) return "secret limo job";
            if (limo.Status == JobStatus.Vacant && x.LimoCreated && phase < Array.IndexOf(LimoPhases, "exitPending")) return "secret limo job";
            if ((x.LimoPhase == "intro" || x.LimoPhase == "removeReady") && limo.Status != JobStatus.Booted) return "secret limo job";
            string need = x.LimoPhase == "revealing" ? "guide" : x.LimoPhase == "intro" ? "intro" : x.LimoPhase == "exiting" ? "departure" : x.LimoPhase == "returning" ? "return" : null;
            if (need != null ? !(e.Present && e.Kind == need) : e.Present && e.Kind != "help") return "secret scene";
            foreach (var id in LimoBays) if (Reserved(s, id) && s.Job(id).Status != JobStatus.Vacant) return "secret bays";
            if (limo.Worker == Alex.Id || limo.AlexBoots) return "secret limo job";
            return null;
        }
    }
}
