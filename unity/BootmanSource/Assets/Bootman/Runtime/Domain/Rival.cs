using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>One queued visit by the rival. TargetSlot is "" until a waiting customer is picked.</summary>
    [Serializable]
    public class RivalEvent { public int At; public string Area = "front"; public int Spot; public string TargetSlot = ""; public int Serial; public string Stage = "pending"; public float Elapsed; }

    public sealed class RivalStage
    {
        public readonly string Id, Speaker, Line, Message; public readonly float Seconds;
        public RivalStage(string id, float seconds, string speaker, string line, string message) { Id = id; Seconds = seconds; Speaker = speaker; Line = line; Message = message; }
    }

    public struct RivalFrame
    {
        public RivalStage Stage; public int Index; public float Elapsed, Progress, TreeDown; public int Remaining;
        public bool StageComplete, Complete, Crying, Scared, CanContinue;
    }

    /// <summary>
    /// The rival boot thief, ported from reference-web/dist/rival.js and the rival functions in engine.js (release 83).
    /// Every 50th paid collection queues a visit. She picks a waiting customer (calm ones first); that customer's payment
    /// is locked until the scene has played through to "finish". The scene itself is presentation: it reports its stage
    /// and elapsed time here so a reload resumes at the committed stage. No money or boots change hands.
    /// </summary>
    public static class Rival
    {
        public const int Every = 50;
        public const int Spots = 6;

        public static readonly RivalStage[] Stages =
        {
            new RivalStage("conspire", 3.2f, "Boot Girl", "Psst. I offer a very exclusive boot relocation service.", "Boot Girl is talking to the waiting driver."),
            new RivalStage("customer", 2.2f, "Driver", "Are you the technician?", "The waiting driver looks confused."),
            new RivalStage("excuse", 2.4f, "Boot Girl", "Technically… I’m near the boots.", "She reaches for a wheel clamp."),
            new RivalStage("approach", 3f, "", "", "Bootman is approaching the waiting customer."),
            new RivalStage("scared", 1.5f, "Boot Girl", "Oh! You’re much earlier than my getaway plan.", "Boot Girl freezes, wide-eyed, as Bootman arrives."),
            new RivalStage("threat", 3f, "Boot Girl", "I'll get those boots next time, Bootman!", "The boot-stealing scheme has been spotted."),
            new RivalStage("retort", 2.6f, "Bootman", "Try getting a parking space first.", "Bootman points at the SUV blocking the lot."),
            new RivalStage("stealth", 2.5f, "Boot Girl", "My SUV is in stealth mode.", "The very visible black SUV is outside every space."),
            new RivalStage("driveway", 2.8f, "Bootman", "It’s parked across the entire driveway.", "That is definitely not a parking space."),
            new RivalStage("premium", 2.2f, "Boot Girl", "That’s premium stealth.", "Boot Girl decides it is time to leave."),
            new RivalStage("run", 2.7f, "", "", "She runs toward her black SUV."),
            new RivalStage("trip", 1.3f, "", "", "Whoops! A theatrical trip interrupts the getaway."),
            new RivalStage("knee", 60f, "Boot Girl", "My getaway has a small knee-related delay!", "She holds her knee and cries for a minute."),
            new RivalStage("stand", 1.3f, "", "", "Boot Girl gets back up."),
            new RivalStage("walk", 2.8f, "", "", "She walks back to her badly parked SUV."),
            new RivalStage("enter", 1f, "", "", "Boot Girl climbs into the black SUV."),
            new RivalStage("building", 3.8f, "", "", "The erratic getaway ends with a bump into the cafe wall."),
            new RivalStage("wallBump", .9f, "Boot Girl", "That wall came out of nowhere!", "BUMP! The SUV clips the building wall."),
            new RivalStage("curb", 3.5f, "", "", "She runs over a curb."),
            new RivalStage("reverse", 2.7f, "", "", "Now she is backing toward a tree…"),
            new RivalStage("treeFall", 1.6f, "", "", "The SUV bumps the tree and knocks it over."),
            new RivalStage("squirrelJump", 1.4f, "", "", "A startled squirrel jumps out of the falling tree."),
            new RivalStage("squirrelFist", 2.5f, "", "", "The squirrel shakes one tiny, indignant fist."),
            new RivalStage("escape", 3.7f, "", "", "Boot Girl drives off toward the imaginary road."),
            new RivalStage("dance", 2.5f, "", "", "Bootman celebrates with a little dance and a jump."),
            new RivalStage("treeRun", 2.8f, "", "", "Bootman runs to help the squirrel."),
            new RivalStage("push", 3.5f, "", "", "He pushes the fallen tree upright."),
            new RivalStage("thanks", 2.7f, "Squirrel", "Thank you", "A happy squirrel thanks Bootman."),
            new RivalStage("finish", .7f, "", "", "The tree is standing. Your boots are safe. Back to work."),
        };

        public static int StageIndex(string id) { for (int i = 0; i < Stages.Length; i++) if (Stages[i].Id == id) return i; return -1; }
        public static string NextStage(string id) { int i = StageIndex(id); return i < 0 || i >= Stages.Length - 1 ? null : Stages[i + 1].Id; }
        public static float Duration() { float t = 0; foreach (var st in Stages) t += st.Seconds; return t; }
        static float Clamp(float v, float lo = 0, float hi = 1) => Math.Max(lo, Math.Min(hi, v));

        public static RivalFrame Frame(string stageId, float elapsed)
        {
            int index = Math.Max(0, StageIndex(stageId)); var stage = Stages[index]; float progress = Clamp(elapsed / stage.Seconds);
            return new RivalFrame
            {
                Stage = stage, Index = index, Elapsed = Clamp(elapsed, 0, stage.Seconds), Progress = progress,
                Remaining = (int)Math.Max(0, Math.Ceiling(stage.Seconds - elapsed)), StageComplete = elapsed >= stage.Seconds,
                Complete = index == Stages.Length - 1 && elapsed >= stage.Seconds,
                TreeDown = index >= 20 && index < 26 ? (index == 20 ? progress : 1) : index == 26 ? 1 - progress : 0,
                Crying = index == 12, Scared = index >= 4 && index <= 9, CanContinue = index == 12,
            };
        }

        public static RivalEvent Current(GameState s) => s.RivalQueue.Count > 0 ? s.RivalQueue[0] : null;
        public static bool Targets(GameState s, string slotId) { foreach (var e in s.RivalQueue) if (e.TargetSlot == slotId) return true; return false; }

        /// <summary>Called by the collection transaction after a paid collection.</summary>
        internal static void OnPaid(GameState s, IRandom rng, string area)
        {
            if (s.Paid % Every != 0) return;
            int spot = Math.Min(Spots - 1, (int)Math.Floor(Math.Max(0, Math.Min(.999999999, rng.Next01())) * Spots));
            s.RivalQueue.Add(new RivalEvent { At = s.Paid, Spot = spot, Area = area });
        }

        /// <summary>Picks the waiting customer she approaches (calm customers before upset ones). Null queue = nothing to do;
        /// an event that stays "pending" means nobody is waiting yet.</summary>
        public static RivalEvent AssignTarget(GameState s)
        {
            var e = Current(s); if (e == null || !string.IsNullOrEmpty(e.TargetSlot)) return e;
            var job = s.JobsIn(e.Area).Where(j => j.SlotId != Secret.LimoId && j.Worker != Alex.Id && j.Status == JobStatus.Booted && j.Wait <= 0 && j.Customer.Present && !j.Customer.CrashCase)
                .OrderBy(j => j.Customer.Upset ? 1 : 0).FirstOrDefault();
            if (job != null) { e.TargetSlot = job.SlotId; e.Serial = job.Vehicle.Serial; e.Stage = Stages[0].Id; e.Elapsed = 0; s.Revision++; }
            return e;
        }

        /// <summary>Presentation reports progress: the same stage further along, or the next stage. Never backwards, never skipping.</summary>
        public static bool Update(GameState s, string stage, float elapsed)
        {
            var e = Current(s); int index = StageIndex(stage);
            if (e == null || string.IsNullOrEmpty(e.TargetSlot) || index < 0 || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0) return false;
            int previous = StageIndex(e.Stage);
            if (index < previous || index > previous + 1 || index == previous && elapsed < e.Elapsed) return false;
            bool stageChanged = index != previous; e.Stage = stage; e.Elapsed = Math.Min(elapsed, Stages[index].Seconds);
            if (stageChanged) s.Revision++;
            return true;
        }

        public static bool Finish(GameState s)
        {
            var e = Current(s);
            if (e == null || e.Stage != "finish" || e.Elapsed < Stages[Stages.Length - 1].Seconds) return false;
            s.RivalQueue.RemoveAt(0); s.RivalsCompleted++; s.Revision++;
            return true;
        }

        internal static string Validate(GameState s)
        {
            if (s.RivalQueue == null || s.RivalsCompleted < 0) return "rival";
            if (s.RivalsCompleted + s.RivalQueue.Count != s.Paid / Every) return "rival count";
            for (int i = 0; i < s.RivalQueue.Count; i++)
            {
                var e = s.RivalQueue[i]; if (e == null) return "rival event";
                if (e.At != (s.RivalsCompleted + i + 1) * Every || e.Spot < 0 || e.Spot >= Spots || !Lots.Playable(e.Area)) return "rival event";
                if (string.IsNullOrEmpty(e.TargetSlot)) { if (e.Stage != "pending" || e.Elapsed != 0 || e.Serial != 0) return "rival pending"; continue; }
                var job = s.Job(e.TargetSlot); int index = StageIndex(e.Stage);
                if (i != 0 || job == null || Lots.AreaOf(e.TargetSlot) != e.Area || job.Status != JobStatus.Booted || job.Wait > 0 || job.Vehicle.Serial != e.Serial || job.Worker == Alex.Id || index < 0) return "rival target";
                if (!(e.Elapsed >= 0 && e.Elapsed <= Stages[index].Seconds)) return "rival time";
            }
            return null;
        }
    }
}
