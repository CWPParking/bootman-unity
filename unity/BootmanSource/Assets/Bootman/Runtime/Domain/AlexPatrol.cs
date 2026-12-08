using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>What Alex is doing on his own lot. Stage: idle, inspecting, installing, waiting, collecting, help.</summary>
    [Serializable]
    public class AlexAutopilot
    {
        public string Stage = "idle"; public string SlotId = ""; public int Serial;
        public float Elapsed, Duration;
        public double WalkSpeed = Alex.WalkSpeed, WorkSpeed = Alex.WorkSpeed;   // speed he started this job with
        public List<string> Scanned = new List<string>();                      // "slot:serial" cars he has looked at (last 512)
    }

    /// <summary>Time Alex has patrolled alone. It schedules his mistakes: one free removal and one discount per window.</summary>
    [Serializable] public class AlexExperience { public double Seconds; public int Window; public bool Free, Discount; }

    public struct AlexPatrolEvent { public string Type, SlotId, Area; }
    public struct AlexAssignResult { public bool Ok, Unchanged; public string Reason, Area; }

    /// <summary>
    /// Alex patrolling one lot by himself, ported from reference-web/dist/alex-autopilot.js and the independent parts of
    /// rookie.js / engine.js (release 83). Bootman assigns him one unlocked lot; he then looks for a violation, inspects
    /// it (2 s), fits two of his own boots at his rookie pace, waits for the driver's call (6 s instead of 20), talks
    /// (8 s, plus the tantrum for an upset driver) and collects for his 3.5-credit commission. Alone he never rings
    /// Bootman: crash and manager cases become ordinary collections. His mistakes are scheduled by experience instead
    /// of rolled: in each window (5 min, then 10, then 15 each) he gives one removal away a third of the way in and one
    /// discount two thirds in, and explains himself before carrying on. When his lot runs dry a new violator turns up.
    /// Driver wait timers stay with PatrolEngine.Tick; this clock only advances Alex's own work.
    /// </summary>
    public static class AlexPatrol
    {
        public const float ConversationSeconds = 8, InspectionSeconds = 2, CallWait = 6, TantrumSeconds = 15;
        public static readonly string[] Stages = { "idle", "inspecting", "installing", "waiting", "collecting", "help" };

        static string Key(string id, int serial) => id + ":" + serial;
        static int Roll(IRandom rng, int n) => n <= 0 ? 0 : Math.Min(n - 1, (int)Math.Floor(Math.Max(0, Math.Min(.999999999, rng.Next01())) * n));

        /// <summary>Whether Alex spots this car first when choosing (a fixed 20% of cars, more with training). Same hash as the web game.</summary>
        public static bool Recognizes(string id, int serial, double recognition)
        {
            uint hash = 2166136261;
            unchecked { foreach (char c in Key(id, serial)) { hash ^= c; hash *= 16777619; } }
            return hash / 4294967296.0 < Math.Max(0, Math.Min(1, recognition));
        }

        public static (double start, double length) MistakeWindow(int index) => index == 0 ? (0, 300) : index == 1 ? (300, 600) : (900 + (index - 2) * 900.0, 900);

        static void Reset(AlexAutopilot a) { a.Stage = "idle"; a.SlotId = ""; a.Serial = 0; a.Elapsed = 0; a.Duration = 0; }
        static void Begin(AlexAutopilot a, string stage, Job job, float duration, SpeedProfile speed)
        { a.Stage = stage; a.SlotId = job.SlotId; a.Serial = job.Vehicle.Serial; a.Elapsed = 0; a.Duration = duration; a.WalkSpeed = speed.WalkSpeed; a.WorkSpeed = speed.WorkSpeed; }
        static WorkTiming Timing(double walk, double work) => ShopRules.Apply(WorkTiming.Default, new SpeedProfile { WalkSpeed = walk, WorkSpeed = work, VanSpeed = 1 });
        static bool Busy(RookieState r) => r.Pending.Present || r.Help.Present || r.Autopilot.Stage == "installing" || r.Autopilot.Stage == "waiting" || r.Autopilot.Stage == "collecting" || r.Autopilot.Stage == "help";

        public static bool Assigned(GameState s) => s.Rookie.Hired && !string.IsNullOrEmpty(s.Rookie.AssignedLot);

        /// <summary>Two of Alex's boots are spoken for while he is walking them to a car he is about to boot.</summary>
        public static int ReservedBoots(GameState s)
        {
            var r = s.Rookie; var a = r.Autopilot; var p = r.Pending; var j = s.Job(a.SlotId);
            return Assigned(s) && a.Stage == "installing" && p.Present && p.Stage == AlexStage.Question && p.SlotId == a.SlotId && p.Serial == a.Serial && j != null && j.Status == JobStatus.Parked && j.Vehicle.Serial == a.Serial ? Rules.BootsPerCar : 0;
        }

        /// <summary>Sends Alex to patrol one unlocked lot on his own. He must finish the job in hand before moving.</summary>
        public static AlexAssignResult Assign(GameState s, string area)
        {
            var r = s.Rookie;
            if (!r.Hired) return new AlexAssignResult { Reason = "not-hired" };
            if (!Lots.Playable(area) || !ShopRules.LotUnlocked(s, area)) return new AlexAssignResult { Reason = "locked" };
            if (r.AssignedLot == area) return new AlexAssignResult { Ok = true, Unchanged = true, Area = area };
            if (Busy(r)) return new AlexAssignResult { Reason = "finish-job" };
            Reset(r.Autopilot); r.AssignedLot = area; r.ReportOpen = false; r.Coaching = ""; s.Revision++;
            return new AlexAssignResult { Ok = true, Area = area };
        }

        /// <summary>"Go patrol on your own": his assigned lot, or the lot of the car he is asking about, or where Bootman stands.
        /// A question he was waiting on is settled his own way: he boots a real violation and drops anything else.</summary>
        public static AlexAssignResult Start(GameState s, string dayKey = null)
        {
            var r = s.Rookie; if (!r.Hired) return new AlexAssignResult { Reason = "not-hired" };
            string area = !string.IsNullOrEmpty(r.AssignedLot) ? r.AssignedLot : r.Pending.Present ? Lots.AreaOf(r.Pending.SlotId) : s.Area;
            if (string.IsNullOrEmpty(r.AssignedLot) && r.Pending.Present)
            {
                if (r.Help.Present) return new AlexAssignResult { Reason = "finish-job" };
                r.AssignedLot = area;
                if (r.Pending.Stage == AlexStage.Question)
                {
                    var job = s.Job(r.Pending.SlotId); var speed = Alex.Speed(s);
                    if (job != null && PatrolEngine.Profile(job)?.Eligible == true) Begin(r.Autopilot, "installing", job, Timelines.InstallationDuration(Timing(speed.WalkSpeed, speed.WorkSpeed)), speed);
                    else Alex.Answer(s, false, null, dayKey);
                }
                r.ReportOpen = false; r.Coaching = ""; s.Revision++;
                return new AlexAssignResult { Ok = true, Area = area };
            }
            return Assign(s, area);
        }

        public static AlexAssignResult Stop(GameState s)
        {
            var r = s.Rookie;
            if (!Assigned(s)) return new AlexAssignResult { Reason = "not-assigned" };
            if (Busy(r)) return new AlexAssignResult { Reason = "finish-job" };
            r.AssignedLot = ""; Reset(r.Autopilot); s.Revision++;
            return new AlexAssignResult { Ok = true };
        }

        /// <summary>Bootman has heard Alex's excuse for a free removal or discount; Alex goes back to work.</summary>
        public static bool AcknowledgeExplanation(GameState s) { if (!s.Rookie.ExplanationPending) return false; s.Rookie.ExplanationPending = false; s.Revision++; return true; }

        /// <summary>Alone, Alex's customer is always an ordinary one: no crash, no manager demand, already greeted.</summary>
        internal static bool PrepareCustomer(GameState s)
        {
            var r = s.Rookie; var job = r.Pending.Present ? s.Job(r.Pending.SlotId) : null;
            if (!Assigned(s) || job == null || !job.Customer.Present || job.Worker != Alex.Id) return false;
            var c = job.Customer; c.CrashCase = false; c.CrashStage = CrashStage.None;
            if (c.Upset) { c.ManagerChecked = true; c.ManagerResolved = true; }
            c.Greeted = true; r.Help = new AlexHelp();
            return true;
        }

        /// <summary>His scheduled result for a collection made alone (scheduledAlexOutcome).</summary>
        internal static AlexResult ScheduledOutcome(RookieState r, IRandom rng)
        {
            var e = r.Experience; var w = MistakeWindow(e.Window);
            while (e.Free && e.Discount && e.Seconds >= w.start + w.length) { e.Window++; e.Free = e.Discount = false; w = MistakeWindow(e.Window); }
            var kind = !e.Free && e.Seconds >= w.start + w.length / 3 ? AlexKind.Free : !e.Discount && e.Seconds >= w.start + w.length * 2 / 3 ? AlexKind.Discount : AlexKind.Full;
            if (kind == AlexKind.Full) return new AlexResult { Present = true, Kind = kind, Received = Rules.Payment, Commission = Alex.Commission };
            if (kind == AlexKind.Free) e.Free = true; else e.Discount = true;
            var choices = r.ExcuseBag.Where(i => Alex.Excuses[i].Kind == kind).ToList();
            if (choices.Count == 0)
            {
                var refill = Enumerable.Range(0, Alex.Excuses.Length).Where(i => Alex.Excuses[i].Kind == kind).ToList();
                for (int i = refill.Count - 1; i > 0; i--) { int j = Roll(rng, i + 1); var t = refill[i]; refill[i] = refill[j]; refill[j] = t; }
                r.ExcuseBag.AddRange(refill); choices = refill;
            }
            int index = choices.Any(i => i != r.LastExcuse) ? choices.First(i => i != r.LastExcuse) : choices[0];
            r.ExcuseBag.Remove(index); r.LastExcuse = index;
            return new AlexResult { Present = true, Kind = kind, ExcuseIndex = index, Received = kind == AlexKind.Free ? 0 : Alex.DiscountedFee, Commission = kind == AlexKind.Free ? 0 : Alex.Commission };
        }

        static bool Protected(GameState s, string id, HashSet<string> blocked) =>
            Secret.Special(s, id) || blocked.Contains(id) || s.Arrival.Active && s.Arrival.SlotId == id || Rival.Targets(s, id) ||
            s.Community.Helpers.Any(h => h.Phase == "guiding" && h.Targets.Any(t => t.SlotId == id));

        /// <summary>His lot has no violation left: a space he waited out fills, or a legal car is replaced, by a violator (refreshAlexPatrol).</summary>
        static bool Refresh(GameState s, string area, IRandom rng, HashSet<string> blocked, List<AlexPatrolEvent> events)
        {
            var slots = Lots.In(area).Where(sl => !sl.StartsVacant && !Protected(s, sl.Id, blocked)).ToList();
            bool hasFire = s.JobsIn(area).Any(j => j.Status != JobStatus.Vacant && j.Vehicle.CaseId == "fire");
            List<string> Choices(SlotDef sl) => Cases.ZoneCases[sl.Zone].Where(id => Cases.Get(id).Eligible && (id != "fire" || !hasFire)).ToList();
            var slot = slots.FirstOrDefault(sl => s.Job(sl.Id).Status == JobStatus.Vacant && Choices(sl).Count > 0)
                ?? slots.FirstOrDefault(sl => s.Job(sl.Id).Status == JobStatus.Parked && PatrolEngine.Profile(s.Job(sl.Id))?.Eligible != true && Choices(sl).Count > 0);
            if (slot == null) return false;
            var job = s.Job(slot.Id);
            if (job.Status == JobStatus.Vacant && job.VacantVisits > 0) { job.VacantVisits--; s.Revision++; return true; }
            if (job.Status == JobStatus.Parked && !job.Inspected) { PatrolEngine.InspectAnywhere(s, slot.Id); return true; }
            var cases = Choices(slot); int color = Roll(rng, VehicleLooks.ColorHex.Length); if (color == job.Vehicle.ColorIndex) color = (color + 1) % VehicleLooks.ColorHex.Length;
            job.Status = JobStatus.Parked; job.Inspected = false; job.Wait = 0; job.VacantVisits = 0; job.Customer = new Customer();
            job.Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = cases[Roll(rng, cases.Count)], ColorIndex = color, Type = VehicleLooks.BodyTypes[Roll(rng, VehicleLooks.BodyTypes.Length)] };
            s.Revision++; events.Add(new AlexPatrolEvent { Type = "patrol-arrival", SlotId = slot.Id, Area = area });
            return true;
        }

        /// <summary>
        /// Advances Alex's own patrol by game seconds and reports what happened (inspection-start, inspected,
        /// installation-start, installed, collection-start, collected, handoff, patrol-arrival). blockedIds are cars
        /// presentation needs left alone right now (for example one Bootman is working on).
        /// </summary>
        public static List<AlexPatrolEvent> Tick(GameState s, float seconds, IRandom rng, string dayKey = null, IEnumerable<string> blockedIds = null)
        {
            var events = new List<AlexPatrolEvent>(); var r = s.Rookie;
            if (!Assigned(s) || !s.Started || s.Remaining <= 0 || !ShopRules.LotUnlocked(s, r.AssignedLot) || r.ExplanationPending) return events;
            var a = r.Autopilot; var blocked = new HashSet<string>(blockedIds ?? Enumerable.Empty<string>()); var speed = Alex.Speed(s);
            float elapsed = float.IsNaN(seconds) || float.IsInfinity(seconds) ? 0 : Math.Max(0, seconds);
            r.Experience.Seconds += elapsed; string area = r.AssignedLot;
            void Event(string type, string id) => events.Add(new AlexPatrolEvent { Type = type, SlotId = id, Area = area });

            if (r.Help.Present && PrepareCustomer(s)) { a.Stage = "waiting"; a.Elapsed = a.Duration = 0; s.Revision++; }
            if (r.ReportOpen) { r.ReportOpen = false; r.Coaching = ""; s.Revision++; }
            var p = r.Pending; var pendingJob = p.Present ? s.Job(p.SlotId) : null;
            if (p.Present && p.Stage == AlexStage.Waiting)
            {
                if (a.SlotId != p.SlotId || a.Serial != p.Serial || a.Stage != "installing" && a.Stage != "waiting" && a.Stage != "collecting") { Begin(a, "waiting", pendingJob, 0, speed); s.Revision++; }
            }
            else if (a.Stage == "help" || a.Stage == "waiting" || a.Stage == "collecting") { Reset(a); s.Revision++; }

            if (a.Stage != "idle")
            {
                var job = s.Job(a.SlotId);
                if (job == null || job.Vehicle.Serial != a.Serial || Lots.AreaOf(a.SlotId) != area || job.Status == JobStatus.Vacant || a.Stage == "inspecting" && job.Status != JobStatus.Parked ||
                    a.Stage == "installing" && (!p.Present || p.SlotId != a.SlotId || p.Stage != AlexStage.Question || job.Status != JobStatus.Parked))
                {
                    if (p.Present && p.Stage == AlexStage.Question && p.SlotId == a.SlotId) r.Pending = new AlexPending();
                    Reset(a); s.Revision++; return events;
                }
                if (Rival.Targets(s, a.SlotId) && p.Present && p.Stage == AlexStage.Waiting)
                {   // the rival picked Alex's customer: the job goes to Bootman
                    string id = a.SlotId; var result = Alex.Collect(s, rng);
                    if (result.Handoff) { Reset(a); r.ReportOpen = false; r.Coaching = ""; Event("handoff", id); }
                    return events;
                }
                if (Protected(s, a.SlotId, blocked)) return events;
            }

            if (a.Stage == "idle")
            {
                if (r.Pending.Present) return events;
                double recognition = EquipmentRules.Effects(s).Recognition;
                var job = s.JobsIn(area).Where(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j)?.Eligible == true && !Protected(s, j.SlotId, blocked))
                    .OrderByDescending(j => Recognizes(j.SlotId, j.Vehicle.Serial, recognition) ? 1 : 0).FirstOrDefault();
                if (job == null) { Refresh(s, area, rng, blocked, events); return events; }
                Begin(a, "inspecting", job, (float)(InspectionSeconds / speed.WorkSpeed), speed); s.Revision++; Event("inspection-start", job.SlotId);
                return events;
            }

            if (a.Stage == "waiting")
            {
                PrepareCustomer(s);
                if (pendingJob == null || pendingJob.Wait > 0 || !pendingJob.Customer.Present) return events;
                Begin(a, "collecting", pendingJob, Timelines.RemovalDuration(Timing(speed.WalkSpeed, speed.WorkSpeed)) + ConversationSeconds + (pendingJob.Customer.Upset ? TantrumSeconds : 0), speed);
                s.Revision++; Event("collection-start", a.SlotId);
                return events;
            }

            a.Elapsed = Math.Min(a.Duration, a.Elapsed + elapsed);
            if (a.Elapsed < a.Duration) return events;

            if (a.Stage == "inspecting")
            {
                var job = s.Job(a.SlotId);
                if (!PatrolEngine.InspectAnywhere(s, a.SlotId)) { Reset(a); return events; }
                bool eligible = PatrolEngine.Profile(job)?.Eligible == true;
                if (eligible && Alex.BootStock(s).Ready < Rules.BootsPerCar) return events; // he waits by the car until two boots come back
                string key = Key(a.SlotId, a.Serial);
                if (!a.Scanned.Contains(key)) a.Scanned.Add(key); if (a.Scanned.Count > 512) a.Scanned.RemoveRange(0, a.Scanned.Count - 512);
                s.Revision++; Event("inspected", a.SlotId);
                if (!eligible) { Reset(a); return events; }
                if (!r.Seen.Contains(key)) r.Seen.Add(key); if (r.Seen.Count > 100) r.Seen.RemoveRange(0, r.Seen.Count - 100);
                r.Pending = new AlexPending { Present = true, SlotId = a.SlotId, Serial = a.Serial, Stage = AlexStage.Question }; r.Coaching = "";
                Begin(a, "installing", job, Timelines.InstallationDuration(Timing(speed.WalkSpeed, speed.WorkSpeed)), speed); Event("installation-start", a.SlotId);
                return events;
            }
            if (a.Stage == "installing")
            {
                string id = a.SlotId; var result = Alex.Answer(s, true, null, dayKey);
                if (!result.Booted) return events;
                a.Stage = "waiting"; a.Elapsed = a.Duration = 0; Event("installed", id);
                return events;
            }
            if (a.Stage == "collecting")
            {
                string id = a.SlotId; var result = Alex.Collect(s, rng);
                if (result.Handoff) { Reset(a); r.ReportOpen = false; r.Coaching = ""; Event("handoff", id); }
                else if (result.Ok && result.Result != null) { r.ReportOpen = false; r.Coaching = ""; Reset(a); Event("collected", id); }
            }
            return events;
        }

        internal static string Validate(GameState s)
        {
            var r = s.Rookie; var a = r.Autopilot; var e = r.Experience;
            if (a == null || e == null || r.AssignedLot == null || a.Scanned == null) return "alex patrol";
            if (r.AssignedLot != "" && (!Lots.Playable(r.AssignedLot) || !ShopRules.LotUnlocked(s, r.AssignedLot))) return "alex lot";
            if (Array.IndexOf(Stages, a.Stage) < 0 || !(a.Elapsed >= 0 && a.Duration >= 0 && a.Duration <= 300 && a.Elapsed <= a.Duration)) return "alex patrol";
            if (!(a.WalkSpeed > 0 && a.WalkSpeed <= 10 && a.WorkSpeed > 0 && a.WorkSpeed <= 10)) return "alex patrol speed";
            if (a.Scanned.Count > 512 || a.Scanned.Distinct().Count() != a.Scanned.Count || a.Scanned.Any(v => v == null || v.Length > 100 || v.LastIndexOf(':') < 1 || s.Job(v.Substring(0, v.LastIndexOf(':'))) == null)) return "alex scanned";
            if (r.AssignedLot == "" && a.Stage != "idle" || !r.Hired && (r.AssignedLot != "" || a.Stage != "idle" || a.Scanned.Count > 0)) return "alex patrol";
            if (a.Stage != "idle")
            {
                var j = s.Job(a.SlotId); var p = r.Pending; bool matching = p.Present && p.SlotId == a.SlotId && p.Serial == a.Serial;
                if (j == null || Lots.AreaOf(a.SlotId) != r.AssignedLot || a.Serial < 1) return "alex patrol job";
                if (a.Stage == "installing" && !(matching && p.Stage == AlexStage.Question) || (a.Stage == "waiting" || a.Stage == "collecting") && !(matching && p.Stage == AlexStage.Waiting)) return "alex patrol job";
                if (a.Stage == "help") return "alex patrol job"; // alone he never asks for help
            }
            var w = MistakeWindow(e.Window);
            if (!(e.Seconds >= 0 && e.Seconds < 1e15) || e.Window < 0 || e.Window > 1000000 || w.start > e.Seconds || r.FreeRemovals < e.Window + (e.Free ? 1 : 0) || r.Discounts < e.Window + (e.Discount ? 1 : 0)) return "alex experience";
            if (!r.Hired && (e.Seconds != 0 || e.Window != 0 || e.Free || e.Discount || r.ExplanationPending)) return "alex experience";
            if (r.ExplanationPending && (!r.LastResult.Present || r.LastResult.Kind == AlexKind.Full)) return "alex explanation";
            if (r.AssignedLot != "" && r.Help.Present) return "alex patrol help";
            return null;
        }
    }
}
