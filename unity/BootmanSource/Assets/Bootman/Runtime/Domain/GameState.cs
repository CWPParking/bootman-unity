using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    /// <summary>Source RULES (engine.js, rules version 27). Credits are integer tenths: 75 = 7.5 displayed.</summary>
    public static class Rules
    {
        public const int Version = 27;
        public const int SaveSchema = 4;          // Unity save schema, independent of the web rules version (1 = front-lot prototype, 2 = front lot only, 3 = four lots)
        public const int Capacity = 8;            // Bootman's personal boots
        public const int StartingCredits = 300;   // 30.0 displayed
        public const int Payment = 75;            // 7.5 displayed
        public const int BootsPerCar = 2;
        public const int ShiftSeconds = 300;
        public const int TipEvery = 10;
        public const int UpsetEvery = 5;
        public const int CrashEvery = 20;
        public const int CrashPayment = 150;
        public const int FirstCallWait = 12;      // first ever job: install() sets wait 12 when paid == 0
        public const int CallWait = 20;
        public const int ArrivalWait = 15;        // traffic.js ARRIVAL_WAIT
        public const int SlowArrivalWait = 30;    // once three or more lots are open
        public const int ReturnGuarantee = 3;     // third empty return to a lot brings a car
        public const float DriveInSeconds = 5f;   // traffic.js DRIVE_IN_SECONDS
        public const int CourtyardCollections = 10;
        public const int LevelTwoCollections = 20;
        public const int LevelThreeCollections = 100;

        public static string FormatCredits(int tenths)
        {
            var whole = tenths / 10; var frac = Math.Abs(tenths % 10);
            if (tenths < 0 && whole == 0) return "-0." + frac;
            return frac == 0 ? whole.ToString() : whole + "." + frac;
        }

        public static int LevelForCollections(int paid) => paid >= LevelThreeCollections ? 3 : paid >= LevelTwoCollections ? 2 : 1;
    }

    public enum JobStatus { Vacant = 0, Parked = 1, Booted = 2 }
    public enum CrashStage { None = 0, Pending = 1, Crashed = 2, Ready = 3 }

    [Serializable]
    public class Vehicle
    {
        public int Serial; public string CaseId; public int ColorIndex; public string Type;
        public Vehicle Clone() => new Vehicle { Serial = Serial, CaseId = CaseId, ColorIndex = ColorIndex, Type = Type };
    }

    /// <summary>Removal-call customer. Present=false means none (kept non-null for Unity JsonUtility).</summary>
    [Serializable]
    public class Customer
    {
        public bool Present;
        public int Number;
        public bool Upset;
        public bool Greeted;
        public int QuipIndex = -1;        // DRIVER_QUIPS (upset customers)
        public int PatientQuipIndex = -1; // PATIENT_QUIPS
        public int LateQuipIndex = -1;    // WAITING_QUIPS after 60s
        public bool LateRemarkDone;
        public float WaitedSeconds;
        public bool CrashCase;            // customer number % 20 == 19: tries to drive off booted (crash.js)
        public CrashStage CrashStage;     // Pending -> Crashed -> Ready; only Ready can pay (15 credits)
        public bool Detour;               // every 10th customer kicks a tire and a bush before paying (presentation)
        public bool PlanterKickDone;      // the detour kick happened (Maintenance.RecordKick)
        public string KickedPlanterId = "";
        public bool CalmChecked, Calmed;  // customer-service handbook roll (upgrade-gameplay.js tryCalmCustomer)
        public bool ManagerChecked, ManagerResolved; // Alex: "I want to speak to your manager"
        public bool AppealChecked;        // the one-in-four story roll has been made for this customer
        public CustomerAppeal Appeal = new CustomerAppeal();

        public bool NeedsGreeting => Present && ((Upset && !Greeted) || (LateQuipIndex >= 0 && !LateRemarkDone));
    }

    [Serializable]
    public class Job
    {
        public string SlotId;
        public JobStatus Status;
        public bool Inspected;
        public float Wait;
        public int VacantVisits;
        public string Worker = "";      // "alex" while Alex is handling this job, otherwise ""
        public string BootOwner = "";   // "alex" when the two boots came from Alex's own stock of 8
        public bool AlexBoots => (string.IsNullOrEmpty(BootOwner) ? Worker : BootOwner) == Alex.Id;
        public Customer Customer = new Customer();
        public Vehicle Vehicle = new Vehicle();
    }

    [Serializable]
    public class Arrival
    {
        public bool Active;
        public string SlotId;
        public string Area = "front";
        public int OldSerial;
        public float Elapsed;
        public Vehicle Vehicle = new Vehicle();
    }

    [Serializable]
    public class LastCollection
    {
        public bool Present; public string SlotId; public int Serial; public int PaidNumber; public int Fee; public int Tip;
        public bool Crash;              // 15-credit repair and removal
        public string Worker = "";      // "alex" for Alex's collections
        public int Commission; public bool Free;
        public int UpgradeTip;          // joke book / bobblehead bonus (tenths)
        public int JokeIndex = -1;      // Jokes.Lines index Bootman told, -1 = none
        public Relief Relief;           // Bootman's answer to a customer's story (None = no story)
        public string AppealId = "";
    }

    [Serializable]
    public class GameState
    {
        public int Schema = Rules.SaveSchema;
        public int RulesVersion = Rules.Version;
        public string Area = FrontLot.AreaId;
        public int Credits = Rules.StartingCredits;
        public int Paid;
        public int TipsTotal;
        public int RepairsPaid;            // crash repairs collected at 15 instead of 7.5
        public int Inspections;
        public int NextSerial;
        public int NextCustomer = 1;
        public int Level = 1;
        public float Remaining = Rules.ShiftSeconds;
        public bool Started;
        public float TrafficWait;
        public long Revision;              // increments on every committed transaction
        public string LastOperationId = "";
        public Arrival Arrival = new Arrival();
        public LastCollection LastCollection = new LastCollection();
        public List<Job> Jobs = new List<Job>();
        public ShopState Shop = new ShopState();
        public EquipmentState Equipment = EquipmentRules.Fresh();
        public UpgradeRewards UpgradeRewards = new UpgradeRewards();
        public RookieState Rookie = new RookieState();
        public FastPassState FastPass = new FastPassState();
        public MercyState Mercy = new MercyState();
        public List<RivalEvent> RivalQueue = new List<RivalEvent>();
        public int RivalsCompleted;
        public CommunityState Community = new CommunityState();
        public MaintenanceState Maintenance = new MaintenanceState();
        public SecretState Secret = new SecretState();
        public LuckyState Lucky = new LuckyState();
        public ScratchState Scratch = new ScratchState();
        public TicketDropState TicketDrops = new TicketDropState();
        public List<DayCount> DailyBoots = new List<DayCount>();
        public BoredomState Boredom = new BoredomState();
        /// <summary>The last 100 caller-supplied operation ids. A request retried with one of these is never applied twice,
        /// even when other transactions were committed in between.</summary>
        public List<string> RecentOperations = new List<string>();

        /// <summary>Visits and empty-return counters per lot (see PatrolEngine.VisitLot).</summary>
        public List<AreaVisit> AreaVisits = new List<AreaVisit>();

        public Job Job(string slotId) { foreach (var j in Jobs) if (j.SlotId == slotId) return j; return null; }
        /// <summary>Jobs in one lot (default: the lot Bootman is in). Presentation draws only these.</summary>
        public IEnumerable<Job> JobsIn(string area = null)
        {
            area ??= Area;
            foreach (var j in Jobs) if (Lots.AreaOf(j.SlotId) == area) yield return j;
        }
        public AreaVisit Visit(string area)
        {
            foreach (var v in AreaVisits) if (v.Area == area) return v;
            var created = new AreaVisit { Area = area, Visits = area == FrontLot.AreaId ? 1 : 0 }; AreaVisits.Add(created); return created;
        }
    }
}
