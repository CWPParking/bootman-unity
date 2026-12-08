using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    public interface IRandom { double Next01(); }

    public sealed class SystemRandom : IRandom
    {
        readonly Random _r; public SystemRandom(int? seed = null) { _r = seed.HasValue ? new Random(seed.Value) : new Random(); }
        public double Next01() => _r.NextDouble();
    }

    public struct PatrolStats { public int Ready, Deployed, Calls, Earned; }

    /// <summary>
    /// Pure patrol rules for the front lot, ported from reference-web/dist/engine.js (release 83):
    /// freshState, stats, inspect, install, tick/welcomeCustomer, greetCustomer, collect, refillArea/nextPatrolRound,
    /// updateLotTraffic/reserveTrafficArrival/completeArrival and restore validation.
    /// Every mutating call either commits completely and bumps Revision, or returns false and changes nothing.
    /// Animations are presentation of an already-committed transaction and never call these twice.
    /// </summary>
    public static class PatrolEngine
    {
        static int Roll(IRandom rng, int n) => n <= 0 ? 0 : Math.Min(n - 1, (int)Math.Floor(rng.Next01() * n));

        public static GameState Fresh()
        {
            var s = new GameState { NextSerial = FrontLot.FirstFreeSerial };
            foreach (var slot in FrontLot.Slots)
                s.Jobs.Add(new Job { SlotId = slot.Id, Status = JobStatus.Parked, Vehicle = slot.Initial.Clone() });
            return s;
        }

        public static CaseProfile Profile(Job job) => Cases.Get(job?.Vehicle?.CaseId);

        public static PatrolStats Stats(GameState s)
        {
            int booted = s.Jobs.Count(j => j.Status == JobStatus.Booted);
            return new PatrolStats
            {
                Deployed = booted * Rules.BootsPerCar,
                Ready = Rules.Capacity - booted * Rules.BootsPerCar,
                Calls = s.Jobs.Count(j => j.Status == JobStatus.Booted && j.Wait <= 0),
                Earned = s.Paid * Rules.Payment + s.TipsTotal,
            };
        }

        static bool ArrivalTarget(GameState s, string id) => s.Arrival.Active && s.Arrival.SlotId == id;

        public static bool Inspect(GameState s, string id)
        {
            var job = s.Job(id);
            if (job == null || job.Status != JobStatus.Parked || ArrivalTarget(s, id)) return false;
            if (!job.Inspected) { s.Inspections++; s.TrafficWait = 0; job.Inspected = true; s.Revision++; }
            return true;
        }

        public static bool CanInstall(GameState s, string id, out string reason)
        {
            var job = s.Job(id); reason = null;
            if (job == null || job.Status != JobStatus.Parked || ArrivalTarget(s, id)) { reason = "This vehicle is not available."; return false; }
            if (!job.Inspected) { reason = "Inspect the vehicle first."; return false; }
            if (Profile(job)?.Eligible != true) { reason = "No verified violation. Enforcement is disabled for this vehicle."; return false; }
            if (Stats(s).Ready < Rules.BootsPerCar) { reason = "You need two ready boots. Collect a removal call first."; return false; }
            return true;
        }

        /// <summary>Commits the boot installation (two driver-side boots leave stock now).</summary>
        public static bool Install(GameState s, string id, string operationId = null)
        {
            if (!CanInstall(s, id, out _)) return false;
            var job = s.Job(id);
            job.Status = JobStatus.Booted;
            job.Customer = new Customer();
            job.Wait = s.Paid == 0 ? Rules.FirstCallWait : Rules.CallWait;
            s.TrafficWait = 0;
            Commit(s, operationId);
            return true;
        }

        static void Commit(GameState s, string op) { s.Revision++; s.LastOperationId = op ?? ("op-" + s.Revision); }

        static IEnumerable<int> ActiveQuipKeys(GameState s, Func<Customer, int> pick, Job except)
            => s.Jobs.Where(j => j != except && j.Status == JobStatus.Booted && j.Customer.Present).Select(j => pick(j.Customer)).Where(i => i >= 0);

        static int DrawQuip(GameState s, Quip[] list, Func<Customer, int> pick, Job job, IRandom rng)
        {
            var active = new HashSet<int>(ActiveQuipKeys(s, pick, job));
            var options = Enumerable.Range(0, list.Length).Where(i => list[i].Matches(job.Vehicle.CaseId) && !active.Contains(i)).ToList();
            if (options.Count == 0) options = Enumerable.Range(0, list.Length).Where(i => list[i].Matches(job.Vehicle.CaseId)).ToList();
            return options.Count == 0 ? -1 : options[Roll(rng, options.Count)];
        }

        static void WelcomeCustomer(GameState s, Job job, IRandom rng)
        {
            if (job.Customer.Present) return;
            int number = s.NextCustomer++;
            bool upset = number % Rules.UpsetEvery == 0;
            bool crashTurn = number % Rules.CrashEvery == Rules.CrashEvery - 1;
            var c = new Customer { Present = true, Number = number, Upset = upset, Greeted = !upset };
            if (upset) c.QuipIndex = DrawQuip(s, Dialogue.DriverQuips, x => x.QuipIndex, job, rng);
            else if (!crashTurn) c.PatientQuipIndex = DrawQuip(s, Dialogue.PatientQuips, x => x.PatientQuipIndex, job, rng);
            // Crash recovery (customer.crashCase, 15-credit repair flow) is not ported yet; crash-turn customers act as
            // ordinary patient customers without a quip until the crash scene exists. Tracked in DEVELOPMENT_STATUS.md.
            c.CrashCase = false;
            job.Customer = c;
        }

        /// <summary>Advances active play by seconds. Returns ids whose removal call became ready.</summary>
        public static List<string> Tick(GameState s, float seconds, IRandom rng)
        {
            var ready = new List<string>();
            if (!s.Started || s.Remaining <= 0 || !(seconds > 0)) return ready;
            float elapsed = Math.Min(seconds, s.Remaining);
            foreach (var job in s.Jobs)
            {
                if (job.Status != JobStatus.Booted) continue;
                float before = job.Wait;
                if (job.Wait > 0)
                {
                    job.Wait = Math.Max(0, job.Wait - elapsed);
                    if (job.Wait == 0) { WelcomeCustomer(s, job, rng); ready.Add(job.SlotId); }
                }
                if (job.Wait == 0 && job.Customer.Present)
                {
                    var c = job.Customer;
                    c.WaitedSeconds += Math.Max(0, elapsed - before);
                    if (c.WaitedSeconds >= Dialogue.WaitingRemarkAfter && c.LateQuipIndex < 0 && !c.LateRemarkDone)
                        c.LateQuipIndex = DrawQuip(s, Dialogue.WaitingQuips, x => x.LateQuipIndex, job, rng);
                }
            }
            UpdateTraffic(s, elapsed, rng);
            s.Remaining = Math.Max(0, s.Remaining - elapsed);
            return ready;
        }

        public static bool Greet(GameState s, string id)
        {
            var job = s.Job(id);
            if (job == null || job.Status != JobStatus.Booted || job.Wait > 0 || !job.Customer.NeedsGreeting) return false;
            job.Customer.Greeted = true;
            if (job.Customer.LateQuipIndex >= 0) job.Customer.LateRemarkDone = true;
            s.Revision++;
            return true;
        }

        public static bool CanCollect(GameState s, string id)
        {
            var job = s.Job(id);
            return job != null && job.Status == JobStatus.Booted && job.Wait <= 0 && job.Customer.Present && !job.Customer.NeedsGreeting;
        }

        /// <summary>One atomic payment: fee, both boots back to stock, tip every 10th paid collection.</summary>
        public static bool Collect(GameState s, string id, IRandom rng, string operationId = null)
        {
            if (!CanCollect(s, id)) return false;
            if (operationId != null && operationId == s.LastOperationId) return false; // duplicate request
            var job = s.Job(id);
            int fee = job.Customer.CrashCase ? Rules.CrashPayment : Rules.Payment;
            int serial = job.Vehicle.Serial;
            job.Status = JobStatus.Vacant; job.Wait = 0; job.VacantVisits = 1 + Roll(rng, 2); job.Inspected = false;
            job.Customer = new Customer();
            s.Credits += fee;
            s.Paid++;
            s.Level = Rules.LevelForCollections(s.Paid);
            int tip = 0;
            if (s.Paid % Rules.TipEvery == 0) { tip = (1 + Roll(rng, 2)) * 10; s.TipsTotal += tip; s.Credits += tip; }
            s.LastCollection = new LastCollection { Present = true, SlotId = id, Serial = serial, PaidNumber = s.Paid, Fee = fee, Tip = tip };
            Commit(s, operationId);
            return true;
        }

        // ---------- Arrivals / refill (traffic.js + refillArea) ----------

        static bool HasLotWork(GameState s, bool includeWaiting) => s.Jobs.Any(j =>
            j.Status == JobStatus.Parked && Profile(j)?.Eligible == true ||
            j.Status == JobStatus.Booted && (includeWaiting || j.Wait <= 0));

        static bool HasFireCar(GameState s) => s.Jobs.Any(j => j.Status != JobStatus.Vacant && j.Vehicle.CaseId == "fire");

        static List<string> TrafficChoices(GameState s, SlotDef slot)
        {
            bool hasFire = HasFireCar(s);
            return Cases.ZoneCases[slot.Zone].Where(id => Cases.Get(id).Eligible && (slot.Zone == "fire" ? id == "fire" && !hasFire : id != "fire")).ToList();
        }

        static List<SlotDef> EmptyTrafficSlots(GameState s) => FrontLot.Slots
            .Where(sl => s.Job(sl.Id).Status == JobStatus.Vacant && TrafficChoices(s, sl).Count > 0).ToList();

        public static bool TrafficEligible(GameState s) => s.Started && !s.Arrival.Active && !HasLotWork(s, false) && EmptyTrafficSlots(s).Count > 0;

        public static float SecondsUntilArrival(GameState s) => TrafficEligible(s) ? Math.Max(0, Rules.ArrivalWait - s.TrafficWait) : Rules.ArrivalWait;

        static void UpdateTraffic(GameState s, float seconds, IRandom rng)
        {
            if (s.Arrival.Active)
            {
                s.Arrival.Elapsed = Math.Min(Rules.DriveInSeconds, s.Arrival.Elapsed + seconds);
                if (s.Arrival.Elapsed >= Rules.DriveInSeconds) CompleteArrival(s);
                return;
            }
            if (!s.Started || s.Remaining <= 0) return;
            if (!TrafficEligible(s)) { s.TrafficWait = 0; return; }
            s.TrafficWait = Math.Min(Rules.ArrivalWait, s.TrafficWait + Math.Max(0, seconds));
            if (s.TrafficWait < Rules.ArrivalWait) return;
            var candidates = EmptyTrafficSlots(s);
            var slot = candidates[Roll(rng, candidates.Count)];
            var job = s.Job(slot.Id); var choices = TrafficChoices(s, slot);
            int color = Roll(rng, VehicleLooks.ColorHex.Length); if (color == job.Vehicle.ColorIndex) color = (color + 1) % VehicleLooks.ColorHex.Length;
            s.TrafficWait = 0;
            s.Arrival = new Arrival
            {
                Active = true, SlotId = slot.Id, OldSerial = job.Vehicle.Serial, Elapsed = 0,
                Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = choices[Roll(rng, choices.Count)], ColorIndex = color, Type = VehicleLooks.BodyTypes[Roll(rng, VehicleLooks.BodyTypes.Length)] }
            };
            s.Revision++;
        }

        static bool CompleteArrival(GameState s)
        {
            var a = s.Arrival; var job = a.Active ? s.Job(a.SlotId) : null;
            if (job == null || a.Elapsed < Rules.DriveInSeconds || job.Vehicle.Serial != a.OldSerial || job.Status != JobStatus.Vacant) { s.Arrival = new Arrival(); return false; }
            job.Status = JobStatus.Parked; job.Inspected = false; job.Wait = 0; job.VacantVisits = 0; job.Customer = new Customer(); job.Vehicle = a.Vehicle.Clone();
            s.Arrival = new Arrival(); s.TrafficWait = 0; s.Revision++;
            return true;
        }

        public static bool CourtyardUnlocked(GameState s) => s.Paid >= Rules.CourtyardCollections;

        public static bool CanStartPatrolRound(GameState s) =>
            !s.Arrival.Active && !CourtyardUnlocked(s) &&
            s.Jobs.Any(j => j.Status == JobStatus.Vacant) && !s.Jobs.Any(j => j.Status == JobStatus.Booted);

        public static List<string> NextPatrolRound(GameState s, IRandom rng)
        {
            if (!CanStartPatrolRound(s)) return new List<string>();
            foreach (var j in s.Jobs) if (j.Status == JobStatus.Vacant) j.VacantVisits = 0;
            return Refill(s, rng, true);
        }

        static List<string> Refill(GameState s, IRandom rng, bool guaranteeViolation)
        {
            var eligible = new List<SlotDef>();
            foreach (var slot in FrontLot.Slots)
            {
                var job = s.Job(slot.Id);
                if (job.Status != JobStatus.Vacant || ArrivalTarget(s, slot.Id)) continue;
                if (job.VacantVisits > 0) { job.VacantVisits--; continue; }
                eligible.Add(slot);
            }
            var arrivals = new List<string>();
            if (eligible.Count == 0) return arrivals;
            for (int i = eligible.Count - 1; i > 0; i--) { int o = Roll(rng, i + 1); var t = eligible[i]; eligible[i] = eligible[o]; eligible[o] = t; }
            int count = 1 + Roll(rng, Math.Max(1, (int)Math.Ceiling(eligible.Count * .6)));
            foreach (var slot in eligible.Take(count))
            {
                var old = s.Job(slot.Id).Vehicle; bool hasFire = HasFireCar(s);
                var choices = (slot.Zone == "delivery30" ? Cases.Delivery30Refill : Cases.ZoneCases[slot.Zone]).Where(id => id != "fire" || !hasFire).ToList();
                if (choices.Count == 0) continue;
                if (guaranteeViolation && arrivals.Count == 0) { var v = choices.Where(id => Cases.Get(id).Eligible).ToList(); if (v.Count > 0) choices = v; }
                int color = Roll(rng, VehicleLooks.ColorHex.Length); if (color == old.ColorIndex) color = (color + 1) % VehicleLooks.ColorHex.Length;
                var job = s.Job(slot.Id);
                job.Status = JobStatus.Parked; job.Inspected = false; job.Wait = 0; job.VacantVisits = 0; job.Customer = new Customer();
                job.Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = choices[Roll(rng, choices.Count)], ColorIndex = color, Type = VehicleLooks.BodyTypes[Roll(rng, VehicleLooks.BodyTypes.Length)] };
                arrivals.Add(slot.Id);
            }
            if (arrivals.Count > 0) { s.TrafficWait = 0; s.Revision++; }
            return arrivals;
        }

        public static void StartShift(GameState s) { if (s.Remaining <= 0) s.Remaining = Rules.ShiftSeconds; s.Started = true; }

        // ---------- Save validation ----------

        /// <summary>Rejects malformed or tampered saves instead of half-loading them. Returns null when valid, otherwise the reason.</summary>
        public static string Validate(GameState s)
        {
            if (s == null) return "missing";
            if (s.Schema != Rules.SaveSchema) return "schema";
            if (s.Area != FrontLot.AreaId) return "area";
            if (s.Jobs == null || s.Jobs.Count != FrontLot.Slots.Count) return "jobs";
            if (s.Paid < 0 || s.TipsTotal < 0 || s.Inspections < 0 || s.NextCustomer < 1) return "counters";
            if (s.Level != Rules.LevelForCollections(s.Paid)) return "level";
            // Until the shop/Alex economy is ported the wallet is fully derived from paid work; any mismatch is tampering.
            if (s.Credits != Rules.StartingCredits + s.Paid * Rules.Payment + s.TipsTotal) return "ledger";
            if (s.TipsTotal > (s.Paid / Rules.TipEvery) * 20 || s.TipsTotal < (s.Paid / Rules.TipEvery) * 10) return "tips";
            if (!(s.Remaining >= 0 && s.Remaining <= Rules.ShiftSeconds)) return "remaining";
            if (!(s.TrafficWait >= 0 && s.TrafficWait <= Rules.ArrivalWait)) return "traffic";
            var serials = new HashSet<int>(); int booted = 0;
            foreach (var slot in FrontLot.Slots)
            {
                var j = s.Jobs.FirstOrDefault(x => x.SlotId == slot.Id);
                if (j == null || s.Jobs.Count(x => x.SlotId == slot.Id) != 1) return "slot " + slot.Id;
                if (j.Vehicle == null || j.Customer == null) return "job shape";
                if (Cases.Get(j.Vehicle.CaseId) == null) return "case";
                if (j.Vehicle.Serial < 1 || j.Vehicle.Serial >= s.NextSerial || !serials.Add(j.Vehicle.Serial)) return "serial";
                if (j.Vehicle.ColorIndex < 0 || j.Vehicle.ColorIndex >= VehicleLooks.ColorHex.Length || Array.IndexOf(VehicleLooks.BodyTypes, j.Vehicle.Type) < 0) return "look";
                if (!Enum.IsDefined(typeof(JobStatus), j.Status)) return "status";
                if (j.Status == JobStatus.Booted)
                {
                    booted++;
                    if (!j.Inspected || Cases.Get(j.Vehicle.CaseId).Eligible != true) return "booted without violation";
                    if (!(j.Wait >= 0 && j.Wait <= Rules.CallWait)) return "wait";
                    if (j.Wait > 0 && j.Customer.Present) return "early customer";
                }
                else if (j.Customer.Present || j.Wait != 0) return "stray customer";
            }
            if (booted * Rules.BootsPerCar > Rules.Capacity) return "boot stock";
            if (s.Arrival == null) return "arrival";
            if (s.Arrival.Active)
            {
                var j = s.Job(s.Arrival.SlotId);
                if (j == null || j.Status != JobStatus.Vacant || j.Vehicle.Serial != s.Arrival.OldSerial) return "arrival slot";
                var v = s.Arrival.Vehicle;
                if (v == null || Cases.Get(v.CaseId)?.Eligible != true || v.Serial < 1 || v.Serial >= s.NextSerial || serials.Contains(v.Serial)) return "arrival vehicle";
                if (!(s.Arrival.Elapsed >= 0 && s.Arrival.Elapsed <= Rules.DriveInSeconds)) return "arrival time";
            }
            return null;
        }
    }
}
