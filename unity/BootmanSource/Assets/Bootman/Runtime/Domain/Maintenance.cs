using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    [Serializable]
    public class PlanterEvent
    {
        public int Id; public string Area = FrontLot.AreaId; public string PlanterId = "";
        public int CausedBy;                 // customer number of the driver who kicked it (always a 10th customer)
        public int DamagedVisit, DueVisit;   // lot visit counts: the caretaker comes out on the fifth return
        public string Stage = "mess"; public float Elapsed; public bool Signed;
    }

    [Serializable] public class MaintenanceState { public int NextId = 1; public List<PlanterEvent> Items = new List<PlanterEvent>(); }

    /// <summary>
    /// Planter damage and cleanup, ported from reference-web/dist/maintenance.js (release 83). Every tenth customer takes
    /// a detour and kicks a planter. The mess stays until Bootman's fifth later return to that lot, when a caretaker
    /// walks out, sweeps up, puts up a sign and has a word with Bootman. Money never changes. Who walks where is
    /// presentation; it reports each stage here. Planter ids are the web game's six (three each side of the entrance);
    /// the Unity scene decides which of its planters they are.
    /// </summary>
    public static class Maintenance
    {
        public const int CleanupReturns = 5;
        public static readonly string[] PlanterIds = { "left-0", "left-1", "left-2", "right-0", "right-1", "right-2" };
        public static readonly string[] Stages = { "walkOut", "right", "sweep", "sign", "approach", "highFive", "praise", "complaint", "return" };
        public static readonly string[] Lines = { "Keep up the good work.", "People just do what ever they want these days with no consequences." };

        public static PlanterEvent Record(GameState s, string area, string planterId) => s.Maintenance.Items.FirstOrDefault(e => e.Area == area && e.PlanterId == planterId);

        /// <summary>The upset driver of this booted car kicks a planter in the current lot (once per customer).
        /// Returns true when a new cleanup was scheduled; a second kick never postpones one already waiting.</summary>
        public static bool RecordKick(GameState s, string carId, string planterId)
        {
            var job = s.Job(carId); var c = job?.Customer;
            if (job == null || job.Status != JobStatus.Booted || !c.Present || !c.Upset || !c.Detour || c.PlanterKickDone || Array.IndexOf(PlanterIds, planterId) < 0) return false;
            c.PlanterKickDone = true; c.KickedPlanterId = planterId; s.Revision++;
            var previous = Record(s, s.Area, planterId);
            if (previous != null && previous.Stage != "done") return false;
            int at = s.Visit(s.Area).Visits; bool signed = previous?.Signed == true;
            if (previous != null) s.Maintenance.Items.Remove(previous);
            s.Maintenance.Items.Add(new PlanterEvent { Id = s.Maintenance.NextId++, Area = s.Area, PlanterId = planterId, CausedBy = c.Number, DamagedVisit = at, DueVisit = at + CleanupReturns, Stage = "mess", Signed = signed });
            return true;
        }

        /// <summary>The cleanup to play in the current lot: one already under way, or the oldest mess that is due. Null when none.</summary>
        public static PlanterEvent Begin(GameState s)
        {
            var e = s.Maintenance.Items.Where(x => x.Area == s.Area && x.Stage != "done" && (x.Stage != "mess" || s.Visit(x.Area).Visits >= x.DueVisit)).OrderBy(x => x.Id).FirstOrDefault();
            if (e != null && e.Stage == "mess") { e.Stage = "walkOut"; e.Elapsed = 0; s.Revision++; }
            return e;
        }

        public static PlanterEvent Event(GameState s, int id) => s.Maintenance.Items.FirstOrDefault(e => e.Id == id);

        /// <summary>Presentation reports scene progress: the same stage with more time, or the next stage.</summary>
        public static bool Update(GameState s, int id, string stage, float elapsed)
        {
            var e = Event(s, id); int index = Array.IndexOf(Stages, stage), old = e == null ? -1 : Array.IndexOf(Stages, e.Stage);
            if (e == null || index < 0 || old < 0 || index < old || index > old + 1 || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0 || index == old && elapsed < e.Elapsed) return false;
            if (index != old) s.Revision++;
            e.Stage = stage; e.Elapsed = Math.Min(30, elapsed);
            if (index > Array.IndexOf(Stages, "sign") || stage == "sign" && elapsed >= 1.8f) e.Signed = true;
            return true;
        }

        public static bool Finish(GameState s, int id)
        {
            var e = Event(s, id); if (e == null || e.Stage != "return") return false;
            e.Stage = "done"; e.Elapsed = 0; e.Signed = true; s.Revision++; return true;
        }

        internal static string Validate(GameState s)
        {
            var m = s.Maintenance; if (m == null || m.Items == null || m.NextId < 1) return "maintenance";
            var ids = new HashSet<int>(); var keys = new HashSet<string>();
            foreach (var e in m.Items)
            {
                if (e == null || !Lots.Playable(e.Area) || Array.IndexOf(PlanterIds, e.PlanterId) < 0 || !keys.Add(e.Area + ":" + e.PlanterId) || e.Id < 1 || e.Id >= m.NextId || !ids.Add(e.Id)) return "maintenance item";
                int visits = s.Visit(e.Area).Visits;
                if (e.CausedBy < 1 || e.CausedBy >= s.NextCustomer || e.CausedBy % (Rules.UpsetEvery * 2) != 0 || e.DamagedVisit < 0 || e.DamagedVisit > visits || e.DueVisit != e.DamagedVisit + CleanupReturns) return "maintenance cause";
                if (e.Stage != "mess" && e.Stage != "done" && Array.IndexOf(Stages, e.Stage) < 0 || !(e.Elapsed >= 0 && e.Elapsed <= 30)) return "maintenance stage";
                if (e.Stage != "mess" && visits < e.DueVisit || e.Stage == "done" && (!e.Signed || e.Elapsed != 0)) return "maintenance stage";
            }
            foreach (var j in s.Jobs)
            {
                var c = j.Customer; if (!c.PlanterKickDone && string.IsNullOrEmpty(c.KickedPlanterId)) continue;
                if (!c.Present || !c.Detour || !c.PlanterKickDone || Array.IndexOf(PlanterIds, c.KickedPlanterId) < 0) return "maintenance kick";
            }
            return null;
        }
    }
}
