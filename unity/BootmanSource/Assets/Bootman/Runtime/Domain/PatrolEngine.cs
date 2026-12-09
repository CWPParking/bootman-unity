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
            AddMissingLots(s);
            return s;
        }

        /// <summary>Adds a job for every lot position the state does not have yet (new game, or a save from before the lot existed).</summary>
        static void AddMissingLots(GameState s)
        {
            var have = new HashSet<string>(s.Jobs.Where(j => j != null).Select(j => j.SlotId));
            foreach (var slot in Lots.All)
            {
                if (have.Contains(slot.Id)) continue;
                var v = slot.Initial.Clone(); v.Serial = s.NextSerial++;
                s.Jobs.Add(new Job { SlotId = slot.Id, Status = slot.StartsVacant ? JobStatus.Vacant : JobStatus.Parked, Inspected = slot.StartsVacant, Vehicle = v });
            }
            foreach (var a in Areas.Core) s.Visit(a.Id);
        }

        public static CaseProfile Profile(Job job) => Cases.Get(job?.Vehicle?.CaseId);

        public static PatrolStats Stats(GameState s)
        {
            // Alex carries his own eight boots; only Bootman's count against the trunk stock.
            int booted = s.Jobs.Count(j => j.Status == JobStatus.Booted && !j.AlexBoots);
            return new PatrolStats
            {
                Deployed = booted * Rules.BootsPerCar,
                Ready = Rules.Capacity - booted * Rules.BootsPerCar,
                Calls = s.Jobs.Count(j => j.Status == JobStatus.Booted && j.Wait <= 0),
                Earned = Earned(s),
            };
        }

        /// <summary>Lifetime earnings from parking work (fees, repairs, tips, upgrade tips) net of Alex's discounts and commission.</summary>
        public static int Earned(GameState s) => s.Paid * Rules.Payment + s.RepairsPaid * (Rules.CrashPayment - Rules.Payment) + s.TipsTotal
            + s.Secret.FirstPaid + s.Secret.SecondPaid + ScratchTickets.Winnings(s.Scratch) + LuckyBreak.Total(s.Lucky)
            + EquipmentRules.RewardTotal(s.UpgradeRewards) - s.Rookie.Discounts * Alex.DiscountAmount - s.Rookie.CommissionTotal - Appeals.DiscountTotal(s.Mercy);

        /// <summary>What the wallet must hold: starting credits + verified grants + earnings - everything spent.</summary>
        public static int ExpectedCredits(GameState s) => Rules.StartingCredits + s.FastPass.Funding + Earned(s)
            - s.Rookie.InvestCost - ShopRules.Spending(s.Shop) - s.Equipment.Spent - s.Community.Donated - s.Secret.Donated - ScratchTickets.Spending(s.Scratch);

        public const int OperationMemory = 100;

        /// <summary>True when this caller-supplied operation id was already committed (a retried request).</summary>
        public static bool IsReplay(GameState s, string operationId) => operationId != null && (operationId == s.LastOperationId || s.RecentOperations.Contains(operationId));

        static bool ArrivalTarget(GameState s, string id) => s.Arrival.Active && s.Arrival.SlotId == id;
        /// <summary>Bootman can only work on cars in the lot he is standing in.</summary>
        public static bool Here(GameState s, string id) => Lots.AreaOf(id) == s.Area;
        static bool Unreachable(GameState s, string id) => ArrivalTarget(s, id) || !Here(s, id) || Secret.Reserved(s, id);

        public static bool Inspect(GameState s, string id) => Here(s, id) && InspectAnywhere(s, id);

        /// <summary>Inspection without the "Bootman is in this lot" rule, for Alex working a lot on his own.</summary>
        internal static bool InspectAnywhere(GameState s, string id)
        {
            var job = s.Job(id);
            if (job == null || job.Status != JobStatus.Parked || ArrivalTarget(s, id) || Secret.Reserved(s, id)) return false;
            if (!job.Inspected) { s.Inspections++; if (Here(s, id)) s.TrafficWait = 0; else s.Visit(Lots.AreaOf(id)).Wait = 0; job.Inspected = true; s.Revision++; }
            return true;
        }

        public static bool CanInstall(GameState s, string id, out string reason)
        {
            var job = s.Job(id); reason = null;
            if (s.Rookie.Pending.Present && s.Rookie.Pending.Stage == AlexStage.Question && s.Rookie.Pending.SlotId == id) { reason = "Alex is asking about this vehicle."; return false; }
            if (job == null || job.Status != JobStatus.Parked || Unreachable(s, id) || id == Secret.LimoId && !Secret.CanInstallLimo(s)) { reason = "This vehicle is not available."; return false; }
            if (!job.Inspected) { reason = "Inspect the vehicle first."; return false; }
            if (Profile(job)?.Eligible != true) { reason = "No verified violation. Enforcement is disabled for this vehicle."; return false; }
            if (Stats(s).Ready < Rules.BootsPerCar) { reason = "You need two ready boots. Collect a removal call first."; return false; }
            return true;
        }

        /// <summary>Commits the boot installation (two driver-side boots leave stock now).</summary>
        /// <param name="dayKey">The player's local date (DailyBoots.Key) for the daily tally; optional.</param>
        public static bool Install(GameState s, string id, string operationId = null, string dayKey = null)
        {
            if (!CanInstall(s, id, out _)) return false;
            var job = s.Job(id);
            job.Worker = ""; job.BootOwner = "";
            ShopRules.ConsumeEnergyJob(s, SpeedKind.Installation);
            BootJob(s, job, dayKey);
            Commit(s, operationId);
            return true;
        }

        static void BootJob(GameState s, Job job, string dayKey)
        {
            job.Status = JobStatus.Booted;
            job.Customer = new Customer();
            job.Wait = s.Paid == 0 ? Rules.FirstCallWait : Rules.CallWait;
            string area = Lots.AreaOf(job.SlotId);
            ClearEmptyReturns(s, area); if (area == s.Area) s.TrafficWait = 0; else s.Visit(area).Wait = 0;
            Community.RecordBoot(s, area); Secret.RecordBoot(s, area); TicketDrops.RecordBoot(s, job); DailyBoots.Record(s, dayKey);
        }

        /// <summary>Alex boots the car he asked about, using two of his own boots (answerRookie → install, worker 'alex').</summary>
        internal static bool InstallForAlex(GameState s, string id, string dayKey = null)
        {
            var job = s.Job(id); var p = s.Rookie.Pending;
            if (!s.Rookie.Hired || !p.Present || p.SlotId != id || p.Stage != AlexStage.Question || job == null || p.Serial != job.Vehicle.Serial) return false;
            bool alone = AlexPatrol.Assigned(s) && Lots.AreaOf(id) == s.Rookie.AssignedLot; // on his own lot he does not need Bootman there
            if (job.Status != JobStatus.Parked || !job.Inspected || ArrivalTarget(s, id) || !alone && !Here(s, id) || Profile(job)?.Eligible != true) return false;
            var stock = Alex.BootStock(s); if (stock.Ready + stock.Reserved < Rules.BootsPerCar) return false;
            job.Worker = Alex.Id; job.BootOwner = Alex.Id;
            BootJob(s, job, dayKey);
            if (alone) job.Wait = AlexPatrol.CallWait;
            return true;
        }

        internal static void Commit(GameState s, string op)
        {
            s.Revision++; s.LastOperationId = op ?? ("op-" + s.Revision);
            if (op == null) return;
            s.RecentOperations.Add(op);
            if (s.RecentOperations.Count > OperationMemory) s.RecentOperations.RemoveRange(0, s.RecentOperations.Count - OperationMemory);
        }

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
            c.Detour = number % (Rules.UpsetEvery * 2) == 0;
            // Customers 19, 39, 59… try to drive off with both boots on and hit the wall (crash.js): 15-credit repair.
            if (job.SlotId == Secret.LimoId) crashTurn = false; // Brian never drives off with the boots on (Unity choice: the web game left this open)
            c.CrashCase = crashTurn; c.CrashStage = crashTurn ? CrashStage.Pending : CrashStage.None;
            job.Customer = c;
        }

        /// <summary>Advances active play by seconds. Returns ids whose removal call became ready.</summary>
        public static List<string> Tick(GameState s, float seconds, IRandom rng)
        {
            var ready = new List<string>();
            if (!s.Started || s.Remaining <= 0 || !(seconds > 0)) return ready;
            float elapsed = Math.Min(seconds, s.Remaining);
            Community.Schedule(s, rng); Secret.Tick(s, elapsed);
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

        /// <summary>The driver tried to leave booted and hit the wall. Presentation calls this when the crash scene starts
        /// (or immediately after a reload: the incident replays from the committed stage).</summary>
        public static bool RecordCrash(GameState s, string id) => AdvanceCrash(s, id, CrashStage.Pending, CrashStage.Crashed);

        /// <summary>Bootman has walked over and assessed the damaged boots; the 15-credit repair can now be collected.</summary>
        public static bool AcknowledgeCrash(GameState s, string id) => AdvanceCrash(s, id, CrashStage.Crashed, CrashStage.Ready);

        static bool AdvanceCrash(GameState s, string id, CrashStage from, CrashStage to)
        {
            var job = s.Job(id);
            if (job == null || job.Worker == Alex.Id || job.Status != JobStatus.Booted || job.Wait > 0 || !job.Customer.Present || !job.Customer.CrashCase || job.Customer.CrashStage != from) return false;
            job.Customer.CrashStage = to; s.Revision++;
            return true;
        }

        public static int RemovalFee(GameState s, string id) { var c = s.Job(id)?.Customer; return c == null || !c.Present ? Rules.Payment : c.CrashCase ? Rules.CrashPayment : Appeals.Fee(c.Appeal); }

        /// <summary>True when Bootman himself can take this payment (Alex's own jobs go through Alex.Collect).</summary>
        public static bool CanCollect(GameState s, string id)
        {
            var job = s.Job(id);
            return job != null && Here(s, id) && (id != Secret.LimoId || Secret.CanCollectLimo(s)) && job.Worker != Alex.Id && !(s.Rookie.Help.Present && s.Rookie.Help.SlotId == id) && Collectable(job)
                && !Rival.Targets(s, id) && !Appeals.Pending(job.Customer);
        }

        static bool Collectable(Job job) => job.Status == JobStatus.Booted && job.Wait <= 0 && job.Customer.Present && !job.Customer.NeedsGreeting
            && (!job.Customer.CrashCase || job.Customer.CrashStage == CrashStage.Ready);

        /// <summary>Why Bootman cannot take this payment yet, or null when he can.</summary>
        public static string CollectBlocker(GameState s, string id)
        {
            var job = s.Job(id);
            if (job == null || job.Status != JobStatus.Booted || job.Wait > 0 || !job.Customer.Present) return "not ready";
            if (job.Worker == Alex.Id || s.Rookie.Help.Present && s.Rookie.Help.SlotId == id) return "alex";
            if (job.Customer.NeedsGreeting) return "greeting";
            if (job.Customer.CrashCase && job.Customer.CrashStage != CrashStage.Ready) return "crash";
            if (Rival.Targets(s, id)) return "rival";
            if (Appeals.Pending(job.Customer)) return "appeal";
            return null;
        }

        /// <summary>One atomic payment: fee, both boots back to stock, tip every 10th paid collection.</summary>
        public static bool Collect(GameState s, string id, IRandom rng, string operationId = null)
        {
            if (!CanCollect(s, id)) return false;
            if (IsReplay(s, operationId)) return false; // duplicate request
            CollectCore(s, s.Job(id), rng, null);
            Commit(s, operationId);
            return true;
        }

        /// <summary>Shared payment transaction (collect in engine.js). outcome is Alex's result, or null for Bootman.</summary>
        internal static void CollectCore(GameState s, Job job, IRandom rng, AlexResult outcome)
        {
            bool alex = outcome != null; var c = job.Customer;
            var relief = !alex && !c.CrashCase && c.Appeal.Present ? c.Appeal.Decision : Relief.None; string appealId = relief != Relief.None ? c.Appeal.Id : "";
            bool crash = c.CrashCase, free = alex ? outcome.Kind == AlexKind.Free : relief == Relief.Free, receptive = !c.Upset || c.Calmed;
            int fee = alex ? outcome.Received : crash ? Rules.CrashPayment : Appeals.Fee(c.Appeal), commission = alex ? outcome.Commission : 0;
            int serial = job.Vehicle.Serial; string id = job.SlotId;
            if (relief == Relief.Discount) s.Mercy.Discounted++;
            if (relief == Relief.Free) s.Mercy.Free++;
            if (crash) s.RepairsPaid++;
            job.Status = JobStatus.Vacant; job.Wait = 0; job.VacantVisits = 1 + Roll(rng, 2); job.Inspected = false;
            job.Customer = new Customer(); job.Worker = ""; job.BootOwner = "";
            s.Credits += fee - commission;
            int tip = 0;
            if (!free)
            {
                s.Paid++;
                s.Level = ShopRules.LevelFor(s);
                if (!alex) ShopRules.ConsumeEnergyJob(s, SpeedKind.Collection);
                if (s.Paid % Rules.TipEvery == 0) { tip = (1 + Roll(rng, 2)) * 10; s.TipsTotal += tip; s.Credits += tip; }
            }
            s.LastCollection = new LastCollection { Present = true, SlotId = id, Serial = serial, PaidNumber = s.Paid, Fee = fee, Tip = tip, Crash = crash, Worker = alex ? Alex.Id : "", Commission = commission, Free = free, Relief = relief, AppealId = appealId };
            if (!free) s.LastCollection.UpgradeTip = EquipmentRules.AwardUpgradeTips(s, alex, receptive, rng, out s.LastCollection.JokeIndex);
            if (id == Secret.LimoId) Secret.LimoCollected(s);
            if (!free) Rival.OnPaid(s, rng, Lots.AreaOf(id));
        }

        // ---------- Arrivals / refill (traffic.js + refillArea) ----------

        static bool HasLotWork(GameState s, string area, bool includeWaiting) => s.JobsIn(area).Any(j => !Secret.Reserved(s, j.SlotId) && (
            j.Status == JobStatus.Parked && Profile(j)?.Eligible == true ||
            j.Status == JobStatus.Booted && (includeWaiting || j.Wait <= 0)));

        // One fire-lane violation per lot at a time.
        static bool HasFireCar(GameState s, string area) => s.JobsIn(area).Any(j => j.Status != JobStatus.Vacant && j.Vehicle.CaseId == "fire");

        static List<string> TrafficChoices(GameState s, SlotDef slot)
        {
            bool hasFire = HasFireCar(s, slot.Area);
            return Cases.ZoneCases[slot.Zone].Where(id => Cases.Get(id).Eligible && (slot.Zone == "fire" ? id == "fire" && !hasFire : id != "fire")).ToList();
        }

        static List<SlotDef> EmptyTrafficSlots(GameState s, string area) => Lots.In(area)
            .Where(sl => !sl.Special && !Secret.Reserved(s, sl.Id) && s.Job(sl.Id).Status == JobStatus.Vacant && !(s.Rookie.Pending.Present && s.Rookie.Pending.SlotId == sl.Id) && TrafficChoices(s, sl).Count > 0).ToList();

        /// <summary>Seconds an idle lot waits for a new car: 15, or 30 once three or more lots are open (traffic.js).</summary>
        public static int ArrivalWait(GameState s) => Areas.Core.Count(a => ShopRules.LotUnlocked(s, a.Id)) >= 3 ? Rules.SlowArrivalWait : Rules.ArrivalWait;

        public static bool TrafficEligible(GameState s) => s.Started && !s.Arrival.Active && !HasLotWork(s, s.Area, false) && EmptyTrafficSlots(s, s.Area).Count > 0;

        public static float SecondsUntilArrival(GameState s) => TrafficEligible(s) ? Math.Max(0, ArrivalWait(s) - s.TrafficWait) : ArrivalWait(s);

        static void ClearEmptyReturns(GameState s, string area) { var v = s.Visit(area); v.EmptyReturns = 0; v.DepartedEmpty = false; }

        static void UpdateTraffic(GameState s, float seconds, IRandom rng)
        {
            if (s.Arrival.Active)
            {
                s.Arrival.Elapsed = Math.Min(Rules.DriveInSeconds, s.Arrival.Elapsed + seconds);
                if (s.Arrival.Elapsed >= Rules.DriveInSeconds) CompleteArrival(s);
                return;
            }
            if (!s.Started || s.Remaining <= 0) return;
            if (!TrafficEligible(s)) { s.TrafficWait = 0; if (HasLotWork(s, s.Area, true)) ClearEmptyReturns(s, s.Area); return; }
            int wait = ArrivalWait(s);
            s.TrafficWait = Math.Min(wait, s.TrafficWait + Math.Max(0, seconds));
            if (s.TrafficWait < wait) return;
            ReserveArrival(s, s.Area, rng);
        }

        static bool ReserveArrival(GameState s, string area, IRandom rng)
        {
            if (s.Arrival.Active) return false;
            var candidates = EmptyTrafficSlots(s, area); if (candidates.Count == 0) return false;
            var slot = candidates[Roll(rng, candidates.Count)];
            var job = s.Job(slot.Id); var choices = TrafficChoices(s, slot);
            int color = Roll(rng, VehicleLooks.ColorHex.Length); if (color == job.Vehicle.ColorIndex) color = (color + 1) % VehicleLooks.ColorHex.Length;
            if (area == s.Area) s.TrafficWait = 0; else s.Visit(area).Wait = 0;
            s.Arrival = new Arrival
            {
                Active = true, SlotId = slot.Id, Area = area, OldSerial = job.Vehicle.Serial, Elapsed = 0,
                Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = choices[Roll(rng, choices.Count)], ColorIndex = color, Type = VehicleLooks.BodyTypes[Roll(rng, VehicleLooks.BodyTypes.Length)] }
            };
            s.Revision++;
            return true;
        }

        static bool CompleteArrival(GameState s)
        {
            var a = s.Arrival; var job = a.Active ? s.Job(a.SlotId) : null;
            if (job == null || a.Elapsed < Rules.DriveInSeconds || job.Vehicle.Serial != a.OldSerial || job.Status != JobStatus.Vacant) { s.Arrival = new Arrival(); return false; }
            job.Status = JobStatus.Parked; job.Inspected = false; job.Wait = 0; job.VacantVisits = 0; job.Customer = new Customer(); job.Vehicle = a.Vehicle.Clone();
            string area = Lots.AreaOf(a.SlotId);
            s.Arrival = new Arrival(); if (area == s.Area) s.TrafficWait = 0; else s.Visit(area).Wait = 0;
            ClearEmptyReturns(s, area); s.Revision++;
            return true;
        }

        public static bool CourtyardUnlocked(GameState s) => s.Paid >= Rules.CourtyardCollections;

        // ---------- Lot travel (engine.js visitLot) ----------

        /// <summary>
        /// Drives Bootman to another unlocked lot. Spaces that emptied while he was away may have new cars (each emptied
        /// space first sits out its VacantVisits), and the third time in a row he returns to a lot with nothing to do, a
        /// violator is guaranteed to drive in.
        /// </summary>
        public static VisitResult VisitLot(GameState s, string area, IRandom rng)
        {
            var none = new VisitResult { Arrivals = new List<string>() };
            if (!Lots.Playable(area) || s.Area == area) return none;
            if (!ShopRules.LotUnlocked(s, area)) { none.Reason = "locked"; return none; }
            string from = s.Area; var left = s.Visit(from); var to = s.Visit(area);
            if (HasLotWork(s, from, true) || s.Arrival.Active && s.Arrival.Area == from) ClearEmptyReturns(s, from); else left.DepartedEmpty = true;
            left.Wait = s.TrafficWait; s.Area = area; s.TrafficWait = to.Wait; to.Wait = 0; to.Visits++;
            Community.OnVisit(s, area); Secret.OnVisit(s, from, area);
            if (to.DepartedEmpty)
            {
                to.DepartedEmpty = false;
                if (HasLotWork(s, area, true)) ClearEmptyReturns(s, area); else to.EmptyReturns = Math.Min(Rules.ReturnGuarantee, to.EmptyReturns + 1);
            }
            var arrivals = Refill(s, area, rng, false);
            if (HasLotWork(s, area, true)) ClearEmptyReturns(s, area);
            else if (s.Started && to.EmptyReturns >= Rules.ReturnGuarantee) ReserveArrival(s, area, rng);
            s.Revision++;
            return new VisitResult { Changed = true, Arrivals = arrivals };
        }

        static bool FrontBay(Job j) => Lots.Get(j.SlotId) is SlotDef d && d.Area == FrontLot.AreaId && !d.StartsVacant;

        public static bool CanStartPatrolRound(GameState s) =>
            !s.Arrival.Active && s.Area == FrontLot.AreaId && !ShopRules.LotUnlocked(s, "courtyard") &&
            s.Jobs.Any(j => FrontBay(j) && j.Status == JobStatus.Vacant) && !s.JobsIn(FrontLot.AreaId).Any(j => j.Status == JobStatus.Booted);

        public static List<string> NextPatrolRound(GameState s, IRandom rng)
        {
            if (!CanStartPatrolRound(s)) return new List<string>();
            foreach (var j in s.JobsIn(FrontLot.AreaId)) if (j.Status == JobStatus.Vacant) j.VacantVisits = 0;
            return Refill(s, FrontLot.AreaId, rng, true);
        }

        static List<string> Refill(GameState s, string area, IRandom rng, bool guaranteeViolation)
        {
            var eligible = new List<SlotDef>();
            foreach (var slot in Lots.In(area))
            {
                var job = s.Job(slot.Id);
                if (slot.StartsVacant || job.Status != JobStatus.Vacant || ArrivalTarget(s, slot.Id) || Secret.Reserved(s, slot.Id)) continue;
                if (job.VacantVisits > 0) { job.VacantVisits--; continue; }
                eligible.Add(slot);
            }
            var arrivals = new List<string>();
            if (eligible.Count == 0) return arrivals;
            for (int i = eligible.Count - 1; i > 0; i--) { int o = Roll(rng, i + 1); var t = eligible[i]; eligible[i] = eligible[o]; eligible[o] = t; }
            int count = 1 + Roll(rng, Math.Max(1, (int)Math.Ceiling(eligible.Count * .6)));
            foreach (var slot in eligible.Take(count))
            {
                var old = s.Job(slot.Id).Vehicle; bool hasFire = HasFireCar(s, area);
                var choices = (slot.Zone == "delivery30" ? Cases.Delivery30Refill : Cases.ZoneCases[slot.Zone]).Where(id => id != "fire" || !hasFire).ToList();
                if (choices.Count == 0) continue;
                if (guaranteeViolation && arrivals.Count == 0) { var v = choices.Where(id => Cases.Get(id).Eligible).ToList(); if (v.Count > 0) choices = v; }
                int color = Roll(rng, VehicleLooks.ColorHex.Length); if (color == old.ColorIndex) color = (color + 1) % VehicleLooks.ColorHex.Length;
                var job = s.Job(slot.Id);
                job.Status = JobStatus.Parked; job.Inspected = false; job.Wait = 0; job.VacantVisits = 0; job.Customer = new Customer();
                job.Vehicle = new Vehicle { Serial = s.NextSerial++, CaseId = choices[Roll(rng, choices.Count)], ColorIndex = color, Type = VehicleLooks.BodyTypes[Roll(rng, VehicleLooks.BodyTypes.Length)] };
                arrivals.Add(slot.Id);
            }
            if (arrivals.Count > 0) { if (area == s.Area) s.TrafficWait = 0; else s.Visit(area).Wait = 0; s.Revision++; }
            return arrivals;
        }

        public static void StartShift(GameState s) { if (s.Remaining <= 0) s.Remaining = Rules.ShiftSeconds; s.Started = true; }

        // ---------- Save validation ----------

        /// <summary>Brings an older save up to the current schema in place. Schema 1 (front-lot prototype) had no shop,
        /// equipment, Alex or crash data: those start fresh and its money and jobs are kept as they were.</summary>
        public static bool Upgrade(GameState s)
        {
            if (s == null || s.Schema < 1 || s.Schema > Rules.SaveSchema) return false;
            s.Mercy ??= new MercyState(); s.RivalQueue ??= new List<RivalEvent>(); s.RecentOperations ??= new List<string>();
            s.Boredom ??= new BoredomState(); DailyBoots.Clean(s);
            if (s.Schema == 1) { s.RivalsCompleted = Math.Max(0, s.Paid) / Rival.Every; s.RivalQueue.Clear(); } // visits missed by the prototype count as done
            if (s.Jobs != null) foreach (var j in s.Jobs) if (j?.Customer != null) j.Customer.Appeal ??= new CustomerAppeal();
            s.Shop ??= new ShopState(); s.Shop.Holiday ??= new HolidayWardrobe(); s.Shop.Holiday.Unlocked ??= new List<string>(); s.Shop.Holiday.Equipped ??= new List<string>(); s.Rookie ??= new RookieState(); s.UpgradeRewards ??= new UpgradeRewards(); s.FastPass ??= new FastPassState();
            if (s.Equipment == null || s.Equipment.Entries == null || s.Equipment.Entries.Count == 0) s.Equipment = EquipmentRules.Fresh();
            if (s.Jobs != null) foreach (var j in s.Jobs) if (j != null) { j.Worker ??= ""; j.BootOwner ??= ""; }
            if (s.Jobs != null && s.Jobs.All(j => j != null) && (s.Community == null || s.Schema == 1)) s.Community = new CommunityState { TotalBooted = Community.TotalBooted(s) };
            if (s.Rookie != null) { s.Rookie.AssignedLot ??= ""; s.Rookie.Autopilot ??= new AlexAutopilot(); s.Rookie.Autopilot.Scanned ??= new List<string>(); s.Rookie.Autopilot.Stage ??= "idle"; s.Rookie.Autopilot.SlotId ??= ""; s.Rookie.Experience ??= new AlexExperience(); }
            s.Arrival ??= new Arrival(); s.AreaVisits ??= new List<AreaVisit>(); s.Maintenance ??= new MaintenanceState(); s.Secret ??= new SecretState(); s.Lucky ??= new LuckyState(); s.Scratch ??= new ScratchState(); s.TicketDrops ??= new TicketDropState();
            if (s.Scratch.Active != null) s.Scratch.Active.HolidayPrize ??= ""; if (s.Scratch.Queued != null) foreach (var q in s.Scratch.Queued) if (q != null) q.HolidayPrize ??= "";
            if (s.Jobs != null) foreach (var j in s.Jobs) if (j?.Customer != null) j.Customer.KickedPlanterId ??= "";
            foreach (var h in s.Community?.Helpers ?? new List<CommunityHelper>()) if (h != null) h.Targets ??= new List<HelperTarget>();
            if (string.IsNullOrEmpty(s.Arrival.Area)) s.Arrival.Area = FrontLot.AreaId;
            foreach (var e in s.RivalQueue) if (e != null && string.IsNullOrEmpty(e.Area)) e.Area = FrontLot.AreaId;
            // Schema 3 opened the Courtyard, Rear and Market lots and schema 4 added the limo's position: older saves get them now.
            if (s.Schema < 4 && s.Jobs != null && s.Jobs.All(j => j != null) && s.AreaVisits.All(v => v != null) && s.NextSerial >= 1) AddMissingLots(s);
            s.Schema = Rules.SaveSchema;
            return true;
        }

        /// <summary>Rejects malformed or tampered saves instead of half-loading them. Returns null when valid, otherwise the reason.</summary>
        public static string Validate(GameState s)
        {
            if (s == null) return "missing";
            if (!Upgrade(s)) return "schema";
            if (!Lots.Playable(s.Area) || !ShopRules.LotUnlocked(s, s.Area)) return "area";
            if (s.Jobs == null || s.Jobs.Count != Lots.All.Count) return "jobs";
            if (s.AreaVisits.Count != Areas.Core.Length) return "visits";
            foreach (var a in Areas.Core)
            {
                var v = s.AreaVisits.FirstOrDefault(x => x != null && x.Area == a.Id);
                if (v == null || v.Visits < 0 || v.EmptyReturns < 0 || v.EmptyReturns > Rules.ReturnGuarantee || !(v.Wait >= 0 && v.Wait <= Rules.SlowArrivalWait)) return "visits";
                if (!ShopRules.LotUnlocked(s, a.Id) && (v.Visits != 0 || v.EmptyReturns != 0 || v.DepartedEmpty || v.Wait != 0)) return "locked lot visited";
            }
            if (s.Paid < 0 || s.TipsTotal < 0 || s.Inspections < 0 || s.NextCustomer < 1) return "counters";
            if (s.Level != ShopRules.LevelFor(s)) return "level";
            if (s.RepairsPaid < 0 || s.RepairsPaid > s.Paid || s.RepairsPaid > s.NextCustomer / Rules.CrashEvery) return "repairs";
            if (s.RecentOperations.Count > OperationMemory || s.RecentOperations.Any(o => o == null)) return "operations";
            var part = ShopRules.Validate(s) ?? Alex.Validate(s) ?? EquipmentRules.Validate(s) ?? Appeals.Validate(s) ?? Rival.Validate(s) ?? Community.Validate(s) ?? Maintenance.Validate(s) ?? Secret.Validate(s) ?? LuckyBreak.Validate(s) ?? Holiday.Validate(s) ?? ScratchTickets.Validate(s) ?? TicketDrops.Validate(s) ?? Boredom.Validate(s);
            if (part != null) return part;
            // The wallet is fully derived from recorded work, grants and purchases; any mismatch is tampering.
            if (s.Credits != ExpectedCredits(s)) return "ledger";
            if (s.TipsTotal > (s.Paid / Rules.TipEvery) * 20 || s.TipsTotal < (s.Paid / Rules.TipEvery) * 10) return "tips";
            if (!(s.Remaining >= 0 && s.Remaining <= Rules.ShiftSeconds)) return "remaining";
            if (!(s.TrafficWait >= 0 && s.TrafficWait <= Rules.SlowArrivalWait)) return "traffic";
            var serials = new HashSet<int>(); int booted = 0, alexBooted = 0; var customers = new HashSet<int>();
            foreach (var slot in Lots.All)
            {
                var j = s.Jobs.FirstOrDefault(x => x.SlotId == slot.Id);
                if (j == null || s.Jobs.Count(x => x.SlotId == slot.Id) != 1) return "slot " + slot.Id;
                if (j.Vehicle == null || j.Customer == null) return "job shape";
                if (Cases.Get(j.Vehicle.CaseId) == null) return "case";
                if (j.Vehicle.Serial < 1 || j.Vehicle.Serial >= s.NextSerial || !serials.Add(j.Vehicle.Serial)) return "serial";
                if (j.Vehicle.ColorIndex < 0 || j.Vehicle.ColorIndex >= VehicleLooks.ColorHex.Length || (slot.Special ? j.Vehicle.Type != "limo" : Array.IndexOf(VehicleLooks.BodyTypes, j.Vehicle.Type) < 0)) return "look";
                if (!Enum.IsDefined(typeof(JobStatus), j.Status)) return "status";
                if (j.Status == JobStatus.Booted)
                {
                    if (!ShopRules.LotUnlocked(s, slot.Area)) return "locked lot";
                    if (j.AlexBoots) alexBooted++; else booted++;
                    if (j.Worker == Alex.Id && !(s.Rookie.Pending.Present && s.Rookie.Pending.SlotId == j.SlotId)) return "alex job";
                    var cu = j.Customer;
                    if (cu.Present && (cu.CrashCase ? cu.CrashStage == CrashStage.None || cu.Number % Rules.CrashEvery != Rules.CrashEvery - 1 : cu.CrashStage != CrashStage.None)) return "crash";
                    if (cu.Present && (cu.Number < 1 || cu.Number >= s.NextCustomer || !customers.Add(cu.Number) || cu.Upset != (cu.Number % Rules.UpsetEvery == 0))) return "customer";
                    if (cu.Present && !cu.Upset && !cu.Greeted) return "customer";
                    // A due call with nobody there could never be collected: its two boots would be stuck forever.
                    if (j.Wait <= 0 && !cu.Present) return "missing customer";
                    if (!j.Inspected || Cases.Get(j.Vehicle.CaseId).Eligible != true) return "booted without violation";
                    if (!(j.Wait >= 0 && j.Wait <= Rules.CallWait)) return "wait";
                    if (j.Wait > 0 && j.Customer.Present) return "early customer";
                }
                else if (j.Customer.Present || j.Wait != 0 || !string.IsNullOrEmpty(j.Worker) || !string.IsNullOrEmpty(j.BootOwner)) return "stray customer";
            }
            if (booted * Rules.BootsPerCar > Rules.Capacity) return "boot stock";
            if (alexBooted * Rules.BootsPerCar > (s.Rookie.Hired ? Alex.BootCapacity : 0)) return "alex boot stock";
            if (s.Arrival == null) return "arrival";
            if (s.Arrival.Active)
            {
                var j = s.Job(s.Arrival.SlotId);
                if (j == null || j.Status != JobStatus.Vacant || j.Vehicle.Serial != s.Arrival.OldSerial || Lots.AreaOf(j.SlotId) != s.Arrival.Area) return "arrival slot";
                var v = s.Arrival.Vehicle;
                if (v == null || Cases.Get(v.CaseId)?.Eligible != true || v.Serial < 1 || v.Serial >= s.NextSerial || serials.Contains(v.Serial)) return "arrival vehicle";
                if (!(s.Arrival.Elapsed >= 0 && s.Arrival.Elapsed <= Rules.DriveInSeconds)) return "arrival time";
            }
            return null;
        }
    }
}
