using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    [Serializable] public class CommunityRequest { public int Id; public string Area = FrontLot.AreaId; public string Stage = "pending"; public float Elapsed; public string Choice = ""; }
    [Serializable] public class CommunityHelper { public int Id; public string OriginArea = FrontLot.AreaId; public bool Departed; public int OtherBoots; public string Phase = "waiting"; public string Stage = "emerge"; public float Elapsed; public List<HelperTarget> Targets = new List<HelperTarget>(); }
    [Serializable] public class HelperTarget { public string SlotId; public int Serial; }

    [Serializable]
    public class CommunityState
    {
        public int TotalBooted;      // accepted installations (cars), never the number of clamps
        public int NextAt;           // installation count that triggers the next request; 0 = not scheduled yet
        public int LastAt;           // installation count of the latest request
        public int Donated, Completed;
        public List<CommunityRequest> Requests = new List<CommunityRequest>();
        public List<CommunityHelper> Helpers = new List<CommunityHelper>();
    }

    /// <summary>
    /// Community encounters, ported from reference-web/dist/community.js (release 83): once in every hundred booted cars a
    /// neighbour asks Bootman for a 4-credit donation. Saying yes costs 4 credits and records a helper. Once Bootman
    /// has left that lot and booted two more cars outside the Rear lot, the helper is waiting on his next visit to the
    /// Rear lot and points out two violations there. Both scenes are presentation; they report their stages here.
    /// </summary>
    public static class Community
    {
        public const int Every = 100;
        public const int Donation = 40;
        public static readonly string[] RequestStages = { "pending", "approach", "asking", "blessing", "leave" };
        public static readonly string[] GuideStages = { "emerge", "runFirst", "pointFirst", "runSecond", "pointSecond", "leave" };
        public const string GuideArea = "service";

        static int Roll(IRandom rng, int n) => n <= 0 ? 0 : Math.Min(n - 1, (int)Math.Floor(Math.Max(0, Math.Min(.999999999, rng.Next01())) * n));

        /// <summary>Every installed car is still booted, was paid for, or was removed free.</summary>
        public static int TotalBooted(GameState s) => s.Paid + s.Rookie.FreeRemovals + s.Mercy.Free + s.Jobs.Count(j => j.Status == JobStatus.Booted);

        internal static void RecordBoot(GameState s, string area)
        {
            var c = s.Community; c.TotalBooted++;
            foreach (var h in c.Helpers) if (h.Phase == "waiting" && h.Departed && area != GuideArea) h.OtherBoots++;
            if (c.NextAt == 0 || c.TotalBooted < c.NextAt) return;
            c.Requests.Add(new CommunityRequest { Id = c.NextAt, Area = area }); c.LastAt = c.NextAt; c.NextAt = 0;
        }

        /// <summary>Picks when the next request happens: a random boot within the current (first time) or next hundred.</summary>
        internal static void Schedule(GameState s, IRandom rng)
        {
            var c = s.Community; if (c.NextAt != 0) return;
            c.NextAt = c.LastAt == 0 ? c.TotalBooted + 1 + Roll(rng, Every - c.TotalBooted % Every) : ((c.LastAt - 1) / Every + 1) * Every + 1 + Roll(rng, Every);
            if (c.NextAt <= c.TotalBooted) c.NextAt = c.TotalBooted + 1;
        }

        /// <summary>Bootman drove to another lot: helpers he has paid for start counting, and show up at the Rear lot when due.</summary>
        internal static void OnVisit(GameState s, string to)
        {
            foreach (var h in s.Community.Helpers)
            {
                if (h.Phase != "waiting") continue;
                h.Departed = true;
                if (to == GuideArea && h.OtherBoots >= 2) h.Phase = "ready";
            }
        }

        /// <summary>The helper's guide visit to play now, or null. It needs Bootman in the Rear lot, no donation request in
        /// the way, and two parked violations to point at (the first two bays that have one).</summary>
        public static CommunityHelper BeginGuide(GameState s)
        {
            if (Current(s) != null || s.Area != GuideArea) return null;
            var h = s.Community.Helpers.FirstOrDefault(x => x.Phase == "guiding" || x.Phase == "ready");
            if (h == null) return null;
            if (h.Phase == "ready")
            {
                var targets = s.JobsIn(GuideArea).Where(j => !Secret.Special(s, j.SlotId) && j.Status == JobStatus.Parked && PatrolEngine.Profile(j)?.Eligible == true).Take(2).ToList();
                if (targets.Count < 2) return null;
                h.Targets = targets.Select(j => new HelperTarget { SlotId = j.SlotId, Serial = j.Vehicle.Serial }).ToList();
                h.Phase = "guiding"; h.Stage = "emerge"; h.Elapsed = 0; s.Revision++;
            }
            return h;
        }

        public static bool UpdateGuide(GameState s, int id, string stage, float elapsed)
        {
            var h = s.Community.Helpers.FirstOrDefault(x => x.Id == id && x.Phase == "guiding"); int index = Array.IndexOf(GuideStages, stage), old = h == null ? -1 : Array.IndexOf(GuideStages, h.Stage);
            if (h == null || index < 0 || index < old || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0) return false;
            if (index != old) s.Revision++;
            h.Stage = stage; h.Elapsed = Math.Min(elapsed, 30);
            return true;
        }

        public static bool FinishGuide(GameState s, int id)
        {
            var h = s.Community.Helpers.FirstOrDefault(x => x.Id == id && x.Phase == "guiding"); if (h == null || h.Stage != "leave") return false;
            s.Community.Helpers.Remove(h); s.Community.Completed++; s.Revision++; return true;
        }

        public static CommunityRequest Current(GameState s) => s.Community.Requests.Count > 0 ? s.Community.Requests[0] : null;

        /// <summary>Starts the oldest waiting request (the neighbour walks up). Null when nobody is asking.</summary>
        public static CommunityRequest Begin(GameState s)
        {
            var r = Current(s); if (r == null) return null;
            if (r.Stage == "pending") { r.Area = s.Area; r.Stage = "approach"; r.Elapsed = 0; s.Revision++; } // he turns up wherever Bootman is
            return r.Area == s.Area ? r : null;
        }

        /// <summary>Presentation reports scene progress. Stages only move forward; the choice decides blessing or leave.</summary>
        public static bool Update(GameState s, string stage, float elapsed)
        {
            var r = Current(s); int index = Array.IndexOf(RequestStages, stage), old = r == null ? -1 : Array.IndexOf(RequestStages, r.Stage);
            if (r == null || index < 1 || old < 1 || index < old || float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed < 0) return false;
            if (index > old && (index > 2 && r.Choice == "" || stage == "blessing" && r.Choice != "yes")) return false; // nobody is blessed or leaves before Bootman answers
            if (index != old) s.Revision++;
            r.Stage = stage; r.Elapsed = Math.Min(elapsed, 30);
            return true;
        }

        public static bool ChooseDonation(GameState s, bool yes, string operationId = null)
        {
            var r = Current(s);
            if (r == null || r.Stage != "asking" || r.Choice != "" || yes && s.Credits < Donation || PatrolEngine.IsReplay(s, operationId)) return false;
            r.Choice = yes ? "yes" : "no"; r.Stage = yes ? "blessing" : "leave"; r.Elapsed = 0;
            if (yes) { s.Credits -= Donation; s.Community.Donated += Donation; s.Community.Helpers.Add(new CommunityHelper { Id = r.Id, OriginArea = r.Area }); }
            PatrolEngine.Commit(s, operationId);
            return true;
        }

        public static bool Finish(GameState s)
        {
            var r = Current(s); if (r == null || r.Stage != "leave" || r.Choice == "") return false;
            s.Community.Requests.RemoveAt(0); s.Revision++; return true;
        }

        internal static string Validate(GameState s)
        {
            var c = s.Community; if (c == null || c.Requests == null || c.Helpers == null) return "community";
            if (c.TotalBooted != TotalBooted(s) || c.Donated < 0 || c.Completed < 0 || c.LastAt < 0 || c.LastAt > c.TotalBooted) return "community count";
            if (c.NextAt != 0 && (c.NextAt <= c.TotalBooted || c.NextAt > c.TotalBooted / Every * Every + 2 * Every)) return "community schedule";
            var ids = new HashSet<int>();
            foreach (var e in c.Requests)
            {
                int stage = e == null ? -1 : Array.IndexOf(RequestStages, e.Stage);
                if (stage < 0 || e.Id < 1 || e.Id > c.TotalBooted || !ids.Add(e.Id) || Areas.Get(e.Area) == null || !(e.Elapsed >= 0 && e.Elapsed <= 30)) return "community request";
                if (e.Choice != "" && e.Choice != "yes" && e.Choice != "no" || stage <= 2 && e.Choice != "" || e.Stage == "blessing" && e.Choice != "yes" || e.Stage == "leave" && e.Choice == "") return "community choice";
            }
            var helpers = new HashSet<int>();
            foreach (var h in c.Helpers)
            {
                if (h == null || h.Id < 1 || h.Id > c.TotalBooted || !helpers.Add(h.Id) || Areas.Get(h.OriginArea) == null || h.OtherBoots < 0 || h.Targets == null) return "community helper";
                if (h.Phase != "waiting" && h.Phase != "ready" && h.Phase != "guiding" || Array.IndexOf(GuideStages, h.Stage) < 0 || !(h.Elapsed >= 0 && h.Elapsed <= 30)) return "community helper";
                if (h.Phase != "waiting" && (!h.Departed || h.OtherBoots < 2)) return "community helper";
                // He points at two Rear lot bays. Bootman may boot those cars mid-visit, or they may be paid off and leave, so the
                // car itself is not checked (the web game's restore rejected such saves); the scene skips a target whose serial changed.
                if (h.Phase == "guiding" && (h.Targets.Count != 2 || h.Targets[0] == null || h.Targets[1] == null || h.Targets[0].SlotId == h.Targets[1].SlotId ||
                    h.Targets.Any(t => Lots.AreaOf(t.SlotId) != GuideArea || t.Serial < 1 || t.Serial >= s.NextSerial))) return "community guide";
                if (h.Phase != "guiding" && h.Targets.Count != 0) return "community guide";
            }
            if (c.Donated != (c.Helpers.Count + c.Completed) * Donation) return "community ledger";
            return null;
        }
    }

    [Serializable] public class DayCount { public string Day; public int Count; }

    /// <summary>Cars booted per local calendar day (daily.js). The caller supplies the player's local date.</summary>
    public static class DailyBoots
    {
        public const int KeepDays = 400;
        public static string Key(DateTime localDate) => localDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        public static int Booted(GameState s, string dayKey) { foreach (var d in s.DailyBoots) if (d.Day == dayKey) return d.Count; return 0; }

        internal static void Record(GameState s, string dayKey)
        {
            if (!Valid(dayKey)) return;
            foreach (var d in s.DailyBoots) if (d.Day == dayKey) { d.Count++; return; }
            s.DailyBoots.Add(new DayCount { Day = dayKey, Count = 1 });
            if (s.DailyBoots.Count > KeepDays) s.DailyBoots.RemoveRange(0, s.DailyBoots.Count - KeepDays);
        }

        static bool Valid(string day) => day != null && DateTime.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

        /// <summary>Like the web game, bad entries are dropped rather than failing the whole save (this is a tally, not money).</summary>
        internal static void Clean(GameState s)
        {
            s.DailyBoots ??= new List<DayCount>();
            s.DailyBoots.RemoveAll(d => d == null || !Valid(d.Day) || d.Count < 0);
        }
    }

    [Serializable] public class BoredomState { public List<string> Bag = new List<string>(); public string Last = ""; }

    public struct BoredomFrame { public string Kind, Line; public float Elapsed, Duration, Progress, Phase, Pulse; public int Reps; public bool Complete; }

    /// <summary>
    /// What Bootman does when nothing has happened for a while (boredom.js): a yawn after two quiet minutes, then a
    /// different idle bit every 30 seconds until the player does something. Presentation only; no rules change.
    /// </summary>
    public static class Boredom
    {
        public const float After = 120, Repeat = 30;
        public static readonly string[] Kinds = { "yawn", "jumpingJacks", "toes", "pushups", "phone", "impatient", "wave" };
        static readonly float[] Seconds = { 4, 5, 6, 7, 8, 7, 4 };
        public static float Duration(string kind) { int i = Array.IndexOf(Kinds, kind); return i < 0 ? 0 : Seconds[i]; }

        /// <summary>Shuffle-bag draw of the six non-yawn bits; never the same one twice in a row.</summary>
        public static string Draw(BoredomState b, IRandom rng)
        {
            if (b.Bag.Count == 0)
            {
                b.Bag = Kinds.Skip(1).ToList();
                for (int i = b.Bag.Count - 1; i > 0; i--) { int j = Math.Min(i, (int)Math.Floor(Math.Max(0, Math.Min(.999999, rng.Next01())) * (i + 1))); var t = b.Bag[i]; b.Bag[i] = b.Bag[j]; b.Bag[j] = t; }
                if (b.Bag[0] == b.Last) { var t = b.Bag[0]; b.Bag[0] = b.Bag[1]; b.Bag[1] = t; }
            }
            var kind = b.Bag[0]; b.Bag.RemoveAt(0); b.Last = kind; return kind;
        }

        public static BoredomFrame Frame(string kind, float elapsed)
        {
            float duration = Duration(kind), progress = duration <= 0 ? 1 : Math.Max(0, Math.Min(1, elapsed / duration)); bool exercise = kind == "jumpingJacks" || kind == "pushups";
            return new BoredomFrame
            {
                Kind = kind, Elapsed = Math.Min(duration, elapsed), Duration = duration, Progress = progress, Phase = elapsed * 6,
                Pulse = exercise ? (float)(1 - Math.Cos(progress * Math.PI * 4)) / 2 : (float)Math.Sin(progress * Math.PI),
                Reps = exercise ? Math.Min(2, (int)Math.Floor(progress * 2)) : 0, Complete = elapsed >= duration,
                Line = kind == "impatient" ? "Hello? You still there?" : kind == "yawn" ? "Yaaawn…" : null,
            };
        }

        internal static string Validate(GameState s)
        {
            var b = s.Boredom; if (b == null || b.Bag == null) return "boredom";
            if (b.Bag.Count > Kinds.Length - 1 || b.Bag.Distinct().Count() != b.Bag.Count || b.Bag.Any(k => Array.IndexOf(Kinds, k) < 1)) return "boredom";
            if (!string.IsNullOrEmpty(b.Last) && (Array.IndexOf(Kinds, b.Last) < 0 || b.Bag.Contains(b.Last))) return "boredom";
            return null;
        }
    }

    /// <summary>Runtime quiet-time clock (not saved). Feed it scaled game time so it freezes with the pause.</summary>
    public sealed class BoredomClock
    {
        float _quiet; bool _afterFirst, _active;
        public float QuietSeconds => _quiet;
        /// <summary>The player did something: start counting again from zero.</summary>
        public void Activity() { _quiet = 0; _afterFirst = false; _active = false; }
        /// <summary>Returns "yawn", "variety" (draw one with Boredom.Draw) or null. enabled=false while Bootman is busy.</summary>
        public string Update(float seconds, bool enabled = true)
        {
            if (!enabled) { Activity(); return null; }
            if (_active) return null;
            _quiet += Math.Max(0, float.IsNaN(seconds) || float.IsInfinity(seconds) ? 0 : seconds);
            if (_quiet < (_afterFirst ? Boredom.Repeat : Boredom.After)) return null;
            _active = true; return _afterFirst ? "variety" : "yawn";
        }
        public void Complete() { _active = false; _quiet = 0; _afterFirst = true; }
    }
}
