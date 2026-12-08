using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    public enum AlexStage { None = 0, Question = 1, Waiting = 2 }
    public enum AlexKind { Full = 0, Discount = 1, Free = 2 }
    public enum AlexHelpKind { None = 0, Crash = 1, Manager = 2 }
    public enum AlexHelpStage { None = 0, Ringing = 1, Accepted = 2 }

    [Serializable] public class AlexPending { public bool Present; public string SlotId = ""; public int Serial; public AlexStage Stage; }
    [Serializable] public class AlexHelp { public bool Present; public string SlotId = ""; public int Serial; public AlexHelpKind Kind; public AlexHelpStage Stage; }

    [Serializable]
    public class AlexResult
    {
        public bool Present; public AlexKind Kind; public int Received, Commission, Net; public int ExcuseIndex = -1;
        public string SlotId = ""; public int Serial, PaidNumber, CompletedNumber;
    }

    /// <summary>Alex, the rookie Bootman can hire at Level 3 (rookie state in rookie.js). Null-free for JsonUtility.</summary>
    [Serializable]
    public class RookieState
    {
        public bool Hired; public int InvestCost, Borrowed; public bool Level3Announced;
        public AlexPending Pending = new AlexPending();
        public AlexHelp Help = new AlexHelp();
        public List<string> Seen = new List<string>();        // "slot:serial" cars Alex has already asked about (last 100)
        public int PaidCollections, Discounts, FreeRemovals, Gross, CommissionTotal;
        public List<int> ExcuseBag = new List<int>(); public int LastExcuse = -1;
        public AlexResult LastResult = new AlexResult();
        public bool ReportOpen; public string Coaching = "";  // "", declined, correct-no, unverified, wrong-yes, stale, handoff
        public string AssignedLot = "";                       // lot Alex patrols on his own (AlexPatrol); "" = he works beside Bootman
        public AlexAutopilot Autopilot = new AlexAutopilot();
        public AlexExperience Experience = new AlexExperience();
        public bool ExplanationPending;                       // he owes Bootman an excuse for a free removal or discount made alone
        public int Completed => PaidCollections + FreeRemovals;
    }

    public sealed class AlexExcuse
    {
        public readonly AlexKind Kind; public readonly string Line, Reply;
        public AlexExcuse(AlexKind kind, string line, string reply) { Kind = kind; Line = line; Reply = reply; }
    }

    public struct AlexStock { public int Capacity, Deployed, Reserved, Ready; }
    public struct AlexAnswer { public bool Ok, Booted, NeedsHelp, Handoff; public string Reason, SlotId; public AlexHelpKind HelpKind; public AlexResult Result; }

    /// <summary>
    /// Supervised Alex, ported from rookie.js and the rookie functions in engine.js (release 83): hire for 150 credits at
    /// Level 3 (the wallet may go negative: he works the debt off), he asks about a car, Bootman answers yes/no, Alex
    /// boots it with his own eight boots, then collects for a 3.5-credit commission and sometimes gives a discount or
    /// a free removal with an excuse. Crash customers and "I want your manager" are handed to Bootman.
    /// Alex patrolling a lot on his own is in AlexPatrol.
    /// </summary>
    public static class Alex
    {
        public const string Id = "alex";
        public const double WalkSpeed = .7, WorkSpeed = .65;
        public const int Commission = 35, HiringCost = 1500, BootCapacity = 8, DiscountAmount = 40, DiscountedFee = 35;
        public const double MistakeChance = .2, ManagerDemandChance = .35;

        public static readonly string[] ManagerDemands =
        {
            "I want to speak to your manager!", "Get your boss out here. I am not discussing this with the trainee!", "I asked for the manager. Call the Bootman Boss!",
        };

        // ROOKIE_EXCUSES from rookie.js. Two lines named real franchises in the web game; Chris asked for no real
        // trademarked names, so those two are reworded (marked) and the rest are verbatim.
        public static readonly AlexExcuse[] Excuses =
        {
            new AlexExcuse(AlexKind.Discount, "Sorry, Boss. He said last time you gave him a 4-credit birthday discount.", "That was a story, Alex. Not a pricing policy."),
            new AlexExcuse(AlexKind.Free, "We flipped a coin, Boss. I lost.", "Our business plan cannot be heads or tails."),
            new AlexExcuse(AlexKind.Discount, "He said he was blind and could not read the sign. Then he drove away before I could ask another question.", "Next time, ask me before changing the fee."),
            new AlexExcuse(AlexKind.Free, "He said the guy sleeping in the bushes gave him permission to park there.", "The bush department does not issue parking permits."),
            new AlexExcuse(AlexKind.Free, "Boss, do not be mad. This girl was so pretty. I just had to help her out.", "We need customer service, Alex. Not a dating strategy."),
            new AlexExcuse(AlexKind.Free, "He said he knew voodoo and would turn the cat into a duck. I am scared of ducks, Boss.", "The cat has requested that you stop negotiating on its behalf."),
            new AlexExcuse(AlexKind.Free, "I swear he was a space wizard. He waved his hand and said, “You will remove these boots for free.”", "A wave of the hand is not a method of payment, Alex."), // reworded
            new AlexExcuse(AlexKind.Discount, "She said it was her birthday. I even sang the song while I took the boots off.", "A song is free, Alex. The removal still has a fee."),
            new AlexExcuse(AlexKind.Free, "He was a church pastor, Boss. He promised I would go to heaven if I helped. He gave me a prayer cloth and everything.", "Keep the prayer cloth. Ask me before giving away a removal."),
            new AlexExcuse(AlexKind.Discount, "He spent all his money on trading cards. He showed me a shiny one. It did look expensive.", "We accept credits, Alex. Not trading cards."), // reworded
            new AlexExcuse(AlexKind.Discount, "One of his pet ants died in his ant farm. I felt bad for him. He said it was the one with the best work ethic.", "Send our condolences. Please keep our fees out of the ant estate."),
            new AlexExcuse(AlexKind.Free, "She said she would come back tomorrow to pay. I probably should not believe every word people tell me.", "That is a very important lesson to learn today."),
        };

        static int Roll(IRandom rng, int n) => n <= 0 ? 0 : Math.Min(n - 1, (int)Math.Floor(Math.Max(0, Math.Min(.999999999, rng.Next01())) * n));
        static string Key(Job j) => j.SlotId + ":" + j.Vehicle.Serial;

        public static bool Unlocked(GameState s) => s.FastPass.Active || s.Paid >= Rules.LevelThreeCollections;

        /// <summary>Call once when the Level 3 / "you can hire Alex" banner has been shown.</summary>
        public static bool AnnounceLevelThree(GameState s) { if (!Unlocked(s) || s.Rookie.Level3Announced) return false; s.Rookie.Level3Announced = true; s.Revision++; return true; }

        public static AlexStock BootStock(GameState s)
        {
            int deployed = s.Jobs.Count(j => j.Status == JobStatus.Booted && j.AlexBoots) * Rules.BootsPerCar, cap = s.Rookie.Hired ? BootCapacity : 0;
            int reserved = AlexPatrol.ReservedBoots(s);
            return new AlexStock { Capacity = cap, Deployed = deployed, Reserved = reserved, Ready = cap - deployed - reserved };
        }

        public static int Debt(GameState s) => Math.Max(0, -s.Credits);

        /// <summary>Alex is slower than Bootman; his own shoes/toolkit tiers improve on that.</summary>
        public static SpeedProfile Speed(GameState s)
        {
            var gear = EquipmentRules.Performance(s, Id);
            return new SpeedProfile { WalkSpeed = WalkSpeed * gear.WalkSpeed, WorkSpeed = WorkSpeed * gear.WorkSpeed, VanSpeed = 1 };
        }

        /// <summary>Hiring costs 150 credits; any shortfall is borrowed (the wallet goes negative). Free with a Fast Pass.</summary>
        public static bool Hire(GameState s, string operationId = null)
        {
            var r = s.Rookie;
            if (!Unlocked(s) || r.Hired || s.Credits < 0 || r.InvestCost != 0 || PatrolEngine.IsReplay(s, operationId)) return false;
            int cost = s.FastPass.Active ? 0 : HiringCost;
            r.InvestCost = cost; r.Borrowed = Math.Max(0, cost - s.Credits); s.Credits -= cost; r.Hired = true;
            PatrolEngine.Commit(s, operationId);
            return true;
        }

        /// <summary>Alex inspects a parked car he has not asked about (the given one, or the first) and asks "boot it?".</summary>
        public static AlexAnswer Ask(GameState s, string id = null)
        {
            var r = s.Rookie;
            if (!r.Hired || r.Pending.Present || r.ReportOpen || r.AssignedLot != "") return new AlexAnswer { Reason = "busy" };
            var choices = s.JobsIn().Where(j => !Secret.Special(s, j.SlotId) && j.Status == JobStatus.Parked && !r.Seen.Contains(Key(j)));
            var job = id != null ? choices.FirstOrDefault(j => j.SlotId == id) : choices.FirstOrDefault();
            if (job == null) return new AlexAnswer { Reason = "no-cars" };
            if (!PatrolEngine.Inspect(s, job.SlotId)) return new AlexAnswer { Reason = "unavailable" };
            r.Seen.Add(Key(job)); if (r.Seen.Count > 100) r.Seen.RemoveRange(0, r.Seen.Count - 100);
            r.Coaching = ""; r.Pending = new AlexPending { Present = true, SlotId = job.SlotId, Serial = job.Vehicle.Serial, Stage = AlexStage.Question };
            s.Revision++;
            return new AlexAnswer { Ok = true, SlotId = job.SlotId };
        }

        /// <summary>Bootman's answer. "Yes" on a verified violation makes Alex boot it; anything else becomes coaching.</summary>
        public static AlexAnswer Answer(GameState s, bool yes, string operationId = null, string dayKey = null)
        {
            var r = s.Rookie; var p = r.Pending;
            if (!r.Hired || !p.Present || p.Stage != AlexStage.Question) return new AlexAnswer { Reason = "unavailable" };
            var job = s.Job(p.SlotId);
            if (job == null || job.Status != JobStatus.Parked || job.Vehicle.Serial != p.Serial)
            { r.Pending = new AlexPending(); r.Coaching = "stale"; r.ReportOpen = true; s.Revision++; return new AlexAnswer { Reason = "stale" }; }
            var profile = PatrolEngine.Profile(job);
            if (!yes || !profile.Eligible)
            {
                r.Coaching = yes ? "wrong-yes" : profile.Eligible ? "declined" : profile.Reason == "Unable to verify" ? "unverified" : "correct-no";
                r.ReportOpen = true; r.Pending = new AlexPending(); s.Revision++;
                return new AlexAnswer { Ok = true, SlotId = p.SlotId };
            }
            var stock = BootStock(s);
            if (stock.Ready + stock.Reserved < Rules.BootsPerCar) return new AlexAnswer { Reason = "boots" };
            if (PatrolEngine.IsReplay(s, operationId) || !PatrolEngine.InstallForAlex(s, p.SlotId, dayKey)) return new AlexAnswer { Reason = "unavailable" };
            p.Stage = AlexStage.Waiting;
            PatrolEngine.Commit(s, operationId);
            return new AlexAnswer { Ok = true, Booted = true, SlotId = p.SlotId };
        }

        static Job WaitingJob(GameState s)
        {
            var p = s.Rookie.Pending; var job = p.Present ? s.Job(p.SlotId) : null;
            return s.Rookie.Hired && p.Stage == AlexStage.Waiting && job != null && job.Status == JobStatus.Booted && job.Vehicle.Serial == p.Serial && job.Wait <= 0 && job.Customer.Present ? job : null;
        }

        /// <summary>Alex cannot handle a crash: he rings Bootman. Returns the open help request, if any.</summary>
        public static AlexHelp CheckHelp(GameState s)
        {
            var r = s.Rookie; if (AlexPatrol.Assigned(s)) { AlexPatrol.PrepareCustomer(s); return null; }
            if (r.Help.Present) return r.Help;
            var job = WaitingJob(s);
            if (job == null || !job.Customer.CrashCase) return null;
            r.Help = new AlexHelp { Present = true, SlotId = job.SlotId, Serial = job.Vehicle.Serial, Kind = AlexHelpKind.Crash, Stage = AlexHelpStage.Ringing };
            s.Revision++; return r.Help;
        }

        public static bool AcknowledgeHelp(GameState s)
        {
            var h = s.Rookie.Help; if (!h.Present || h.Stage != AlexHelpStage.Ringing) return false;
            h.Stage = AlexHelpStage.Accepted; s.Revision++; return true;
        }

        /// <summary>Bootman arrives. Manager demand: the customer is settled and Alex can collect. Crash: the job becomes
        /// Bootman's (the two boots are still Alex's and return to Alex's stock when Bootman collects the repair).</summary>
        public static bool FinishHelp(GameState s)
        {
            var r = s.Rookie; var h = r.Help; var job = h.Present ? s.Job(h.SlotId) : null;
            if (!h.Present || h.Stage != AlexHelpStage.Accepted || job == null || job.Status != JobStatus.Booted || job.Vehicle.Serial != h.Serial) return false;
            if (h.Kind == AlexHelpKind.Manager) { job.Customer.ManagerResolved = true; PatrolEngine.Greet(s, h.SlotId); }
            else { job.Worker = ""; r.Pending = new AlexPending(); r.Coaching = "handoff"; r.ReportOpen = false; }
            r.Help = new AlexHelp(); s.Revision++; return true;
        }

        static AlexResult Outcome(RookieState r, IRandom rng)
        {
            if (rng.Next01() >= MistakeChance) return new AlexResult { Present = true, Kind = AlexKind.Full, Received = Rules.Payment, Commission = Commission };
            if (r.ExcuseBag.Count == 0)
            {
                r.ExcuseBag = Enumerable.Range(0, Excuses.Length).ToList();
                for (int i = r.ExcuseBag.Count - 1; i > 0; i--) { int j = Roll(rng, i + 1); var t = r.ExcuseBag[i]; r.ExcuseBag[i] = r.ExcuseBag[j]; r.ExcuseBag[j] = t; }
                if (r.ExcuseBag[0] == r.LastExcuse) { var t = r.ExcuseBag[0]; r.ExcuseBag[0] = r.ExcuseBag[1]; r.ExcuseBag[1] = t; }
            }
            int index = r.ExcuseBag[0]; r.ExcuseBag.RemoveAt(0); r.LastExcuse = index; var kind = Excuses[index].Kind;
            return new AlexResult { Present = true, Kind = kind, ExcuseIndex = index, Received = kind == AlexKind.Free ? 0 : DiscountedFee, Commission = kind == AlexKind.Free ? 0 : Commission };
        }

        /// <summary>
        /// Alex takes the payment for his booted car (collectRookie). May instead ring Bootman (crash, or a 35% chance an
        /// upset customer demands the manager). On success the result says what he actually charged and why.
        /// </summary>
        public static AlexAnswer Collect(GameState s, IRandom rng, string operationId = null)
        {
            var r = s.Rookie; var job = WaitingJob(s);
            if (job == null) return new AlexAnswer { Reason = "unavailable" };
            if (PatrolEngine.IsReplay(s, operationId)) return new AlexAnswer { Reason = "duplicate" };
            bool alone = AlexPatrol.Assigned(s); if (alone) AlexPatrol.PrepareCustomer(s);
            var help = CheckHelp(s);
            if (help != null) return new AlexAnswer { Ok = true, NeedsHelp = true, SlotId = help.SlotId, HelpKind = help.Kind };
            if (Rival.Targets(s, job.SlotId))
            {   // the rival has picked Alex's customer: Bootman takes the job over (the boots stay Alex's)
                job.Worker = ""; r.Pending = new AlexPending(); r.Coaching = "handoff"; r.ReportOpen = true; s.Revision++;
                return new AlexAnswer { Ok = true, Handoff = true, SlotId = job.SlotId };
            }
            var c = job.Customer;
            if (c.Upset && !c.ManagerChecked && !alone)
            {
                c.ManagerChecked = true; s.Revision++;
                if (rng.Next01() < ManagerDemandChance)
                {
                    r.Help = new AlexHelp { Present = true, SlotId = job.SlotId, Serial = job.Vehicle.Serial, Kind = AlexHelpKind.Manager, Stage = AlexHelpStage.Ringing };
                    return new AlexAnswer { Ok = true, NeedsHelp = true, SlotId = job.SlotId, HelpKind = AlexHelpKind.Manager };
                }
            }
            PatrolEngine.Greet(s, job.SlotId);
            var outcome = alone ? AlexPatrol.ScheduledOutcome(r, rng) : Outcome(r, rng); string id = job.SlotId;
            if (alone && outcome.Kind != AlexKind.Full) r.ExplanationPending = true; int serial = job.Vehicle.Serial;
            PatrolEngine.CollectCore(s, job, rng, outcome);
            if (outcome.Kind == AlexKind.Free) r.FreeRemovals++; else { r.PaidCollections++; if (outcome.Kind == AlexKind.Discount) r.Discounts++; }
            r.Gross += outcome.Received; r.CommissionTotal += outcome.Commission; r.Pending = new AlexPending(); r.Coaching = ""; r.ReportOpen = true;
            outcome.SlotId = id; outcome.Serial = serial; outcome.Net = outcome.Received - outcome.Commission; outcome.PaidNumber = s.Paid; outcome.CompletedNumber = r.Completed;
            r.LastResult = outcome;
            PatrolEngine.Commit(s, operationId);
            return new AlexAnswer { Ok = true, SlotId = id, Result = outcome };
        }

        /// <summary>Closes Alex's report / coaching card so he can ask about the next car.</summary>
        public static bool AcknowledgeReport(GameState s)
        {
            if (!s.Rookie.ReportOpen) return false;
            s.Rookie.ReportOpen = false; s.Rookie.Coaching = ""; s.Revision++; return true;
        }

        static readonly string[] Coachings = { "", "declined", "correct-no", "unverified", "wrong-yes", "stale", "handoff" };

        internal static string Validate(GameState s)
        {
            var r = s.Rookie;
            if (r == null || r.Pending == null || r.Help == null || r.Seen == null || r.ExcuseBag == null || r.LastResult == null || r.Autopilot == null || r.Experience == null) return "alex";
            if ((r.Hired || r.Level3Announced) && !Unlocked(s)) return "alex locked";
            if (r.PaidCollections < 0 || r.Discounts < 0 || r.FreeRemovals < 0 || r.PaidCollections > s.Paid || r.Discounts > r.PaidCollections) return "alex counters";
            if (r.Gross != r.PaidCollections * Rules.Payment - r.Discounts * DiscountAmount || r.CommissionTotal != r.PaidCollections * Commission) return "alex ledger";
            if (r.InvestCost != 0 && r.InvestCost != HiringCost || r.Borrowed < 0 || r.Borrowed > r.InvestCost || !r.Hired && r.InvestCost != 0) return "alex investment";
            if (r.Seen.Count > 100 || r.Seen.Distinct().Count() != r.Seen.Count || r.Seen.Any(v => v == null || v.Length > 80 || v.LastIndexOf(':') < 1)) return "alex seen";
            bool ValidExcuse(int i) => i >= 0 && i < Excuses.Length;
            if (r.ExcuseBag.Count > Excuses.Length || r.ExcuseBag.Distinct().Count() != r.ExcuseBag.Count || r.ExcuseBag.Any(i => !ValidExcuse(i)) || r.LastExcuse != -1 && !ValidExcuse(r.LastExcuse)) return "alex excuses";
            if (Array.IndexOf(Coachings, r.Coaching ?? "?") < 0) return "alex coaching";
            var p = r.Pending;
            if (p.Present)
            {
                var job = s.Job(p.SlotId);
                if (p.Stage == AlexStage.None || job == null || p.Serial < 1 || job.Vehicle.Serial != p.Serial || !job.Inspected) return "alex pending";
                if (p.Stage == AlexStage.Question ? job.Status != JobStatus.Parked : job.Status != JobStatus.Booted || job.Worker != Id) return "alex pending";
            }
            var h = r.Help;
            if (h.Present)
            {
                var job = s.Job(h.SlotId);
                if (!r.Hired || !p.Present || p.Stage != AlexStage.Waiting || h.SlotId != p.SlotId || h.Serial != p.Serial || h.Kind == AlexHelpKind.None || h.Stage == AlexHelpStage.None) return "alex help";
                if (job == null || job.Status != JobStatus.Booted || job.Wait > 0 || !job.Customer.Present) return "alex help";
                var c = job.Customer;
                if (h.Kind == AlexHelpKind.Crash ? !c.CrashCase : !c.Upset || c.CrashCase || !c.ManagerChecked || c.ManagerResolved) return "alex help";
            }
            var res = r.LastResult;
            if (res.Present)
            {
                int received = res.Kind == AlexKind.Full ? Rules.Payment : res.Kind == AlexKind.Discount ? DiscountedFee : 0, commission = res.Kind == AlexKind.Free ? 0 : Commission;
                if (res.Received != received || res.Commission != commission || res.Net != received - commission || res.PaidNumber < 0 || res.PaidNumber > s.Paid || res.CompletedNumber != r.Completed || s.Job(res.SlotId) == null) return "alex result";
                if (res.Kind == AlexKind.Full ? res.ExcuseIndex != -1 : !ValidExcuse(res.ExcuseIndex) || Excuses[res.ExcuseIndex].Kind != res.Kind) return "alex result";
            }
            if (r.Completed > 0 && !res.Present || r.ReportOpen && !res.Present && string.IsNullOrEmpty(r.Coaching)) return "alex report";
            var patrol = AlexPatrol.Validate(s); if (patrol != null) return patrol;
            if (!r.Hired && (h.Present || p.Present || r.ReportOpen || !string.IsNullOrEmpty(r.Coaching) || r.Seen.Count > 0 || r.Completed > 0 || r.ExcuseBag.Count > 0 || r.LastExcuse != -1 || res.Present)) return "alex not hired";
            return null;
        }
    }
}
