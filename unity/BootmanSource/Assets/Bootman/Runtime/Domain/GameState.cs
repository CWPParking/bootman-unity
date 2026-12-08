using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    /// <summary>Source RULES (engine.js, rules version 27). Credits are integer tenths: 75 = 7.5 displayed.</summary>
    public static class Rules
    {
        public const int Version = 27;
        public const int SaveSchema = 1;          // Unity save schema, independent of the web rules version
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
        public bool CrashCase;            // every 20th customer in source; crash flow not yet ported (see DEVELOPMENT_STATUS)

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
        public Customer Customer = new Customer();
        public Vehicle Vehicle = new Vehicle();
    }

    [Serializable]
    public class Arrival
    {
        public bool Active;
        public string SlotId;
        public int OldSerial;
        public float Elapsed;
        public Vehicle Vehicle = new Vehicle();
    }

    [Serializable]
    public class LastCollection
    {
        public bool Present; public string SlotId; public int Serial; public int PaidNumber; public int Fee; public int Tip;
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

        public Job Job(string slotId) { foreach (var j in Jobs) if (j.SlotId == slotId) return j; return null; }
    }
}
