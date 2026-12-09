using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    // ====================================================================== Lucky break wheel

    [Serializable]
    public class LuckyState
    {
        public List<int> Counts = new List<int>(new int[LuckyBreak.Sectors.Length]);
        public long LastSpinAt = -1;   // wall-clock ms of the last spin; -1 = never
        public long LastClock; public int LastSector = -1;
    }

    public struct LuckyAvailability { public long Clock, RemainingMs; public bool Ready; }
    public struct LuckyResult { public bool Ok; public string Reason; public int Sector, Credits; public long RemainingMs; }

    /// <summary>The free prize wheel, ported from reference-web/dist/lucky-break.js (release 83): ten equal sectors, one
    /// spin a minute of wall-clock time, prizes in tenths of a credit (0, 0.5, 1, 0, 2, 0.5, 0, 1, 5, 10).</summary>
    public static class LuckyBreak
    {
        public const long CooldownMs = 60_000;
        public static readonly int[] Sectors = { 0, 5, 10, 0, 20, 5, 0, 10, 50, 100 };

        public static int Total(LuckyState g) { int sum = 0; for (int i = 0; i < Sectors.Length && i < g.Counts.Count; i++) sum += g.Counts[i] * Sectors[i]; return sum; }

        public static LuckyAvailability Available(GameState s, long nowMs)
        {
            var g = s.Lucky; long clock = Math.Max(g.LastClock, Math.Max(0, nowMs)), remaining = g.LastSpinAt < 0 ? 0 : Math.Max(0, CooldownMs - (clock - g.LastSpinAt));
            return new LuckyAvailability { Clock = clock, RemainingMs = remaining, Ready = remaining == 0 };
        }

        public static LuckyResult Spin(GameState s, long nowMs, IRandom rng, string operationId = null)
        {
            if (!s.Started) return new LuckyResult { Reason = "not-started" };
            if (nowMs < 0) return new LuckyResult { Reason = "clock" };
            if (PatrolEngine.IsReplay(s, operationId)) return new LuckyResult { Reason = "duplicate" };
            var a = Available(s, nowMs); var g = s.Lucky;
            if (!a.Ready) { g.LastClock = a.Clock; return new LuckyResult { Reason = "cooldown", RemainingMs = a.RemainingMs }; }
            double roll = rng.Next01(); if (double.IsNaN(roll) || roll < 0 || roll >= 1) return new LuckyResult { Reason = "random" };
            int sector = (int)Math.Floor(roll * Sectors.Length), credits = Sectors[sector];
            g.Counts[sector]++; g.LastSector = sector; g.LastSpinAt = a.Clock; g.LastClock = a.Clock; s.Credits += credits;
            PatrolEngine.Commit(s, operationId);
            return new LuckyResult { Ok = true, Sector = sector, Credits = credits };
        }

        internal static string Validate(GameState s)
        {
            var g = s.Lucky; if (g == null || g.Counts == null || g.Counts.Count != Sectors.Length || g.Counts.Any(c => c < 0 || c > 10_000_000) || g.LastClock < 0) return "lucky";
            long spins = g.Counts.Sum(c => (long)c);
            if (spins == 0) { if (g.LastSpinAt != -1 || g.LastSector != -1 || g.LastClock != 0) return "lucky"; }
            else if (g.LastSpinAt < 0 || g.LastSpinAt > g.LastClock || g.LastSector < 0 || g.LastSector >= Sectors.Length || g.Counts[g.LastSector] == 0 || g.LastSpinAt < (spins - 1) * CooldownMs) return "lucky";
            return null;
        }
    }

    // ====================================================================== Scratch tickets

    [Serializable] public class ScratchQueued { public int Number, PrizeIndex; public string HolidayPrize = ""; }
    [Serializable] public class ScratchTicket { public bool Present; public int Number, PrizeIndex; public List<int> Cells = new List<int>(); public bool Revealed; public string HolidayPrize = ""; /* clothing instead of credits: a Holiday prize id, or "" */ }

    [Serializable]
    public class ScratchState
    {
        public List<int> Counts = new List<int>(new int[ScratchTickets.Prizes.Length]);
        public int Bought, Found;
        public List<ScratchQueued> Queued = new List<ScratchQueued>();
        public long LastBoughtAt = -1, LastClock;
        public ScratchTicket Active = new ScratchTicket();
    }

    public struct ScratchAvailability { public long Clock, RemainingMs; public bool Pending, Affordable, Ready; }
    public struct ScratchResult
    {
        public bool Ok, Changed, NewlyRevealed; public string Reason; public int Number, Credits; public long RemainingMs; public float Progress;
        public string HolidayPrize;      // on reveal: the clothing prize id this ticket carried, else null
        public List<string> NewParts;    // on reveal: the pieces actually added to the wardrobe (may be empty if a queued ticket repeated one)
    }

    /// <summary>
    /// Scratch tickets, ported from reference-web/dist/scratch-ticket.js (release 83). A ticket costs 2 credits, one a
    /// minute, and its prize is fixed when bought: 50% nothing, 20% 1, 15% 2, 10% 5, 4% 10, 1% 25 credits. The foil is
    /// a 32 x 12 grid; scratching 40% of it reveals and pays the prize. Tickets found on the ground (TicketDrops) are
    /// free and queue up behind the one being scratched; a quarter of them carry holiday clothing instead of "no prize" (Holiday.cs).
    /// Buying is OFF: docs/GAME_REQUIREMENTS.md ("Promotion and found tickets") says found tickets only, and Chris
    /// confirmed that on 2026-12-09. The web purchase rule stays behind PurchasesEnabled only so its tests keep
    /// describing the source game; nothing in the game may turn it on or offer a buy button.
    /// </summary>
    public static class ScratchTickets
    {
        public const int Price = 20, Cols = 32, Rows = 12, Cells = Cols * Rows;
        public const long CooldownMs = 60_000;
        public static bool PurchasesEnabled = false;
        public static readonly int RevealCells = (int)Math.Ceiling(Cells * .4);
        public static readonly (int credits, int chance)[] Prizes = { (0, 50), (10, 20), (20, 15), (50, 10), (100, 4), (250, 1) };

        public static int Winnings(ScratchState g) { int sum = 0; for (int i = 0; i < Prizes.Length && i < g.Counts.Count; i++) sum += g.Counts[i] * Prizes[i].credits; return sum; }
        public static int Spending(ScratchState g) => g.Bought * Price;
        /// <summary>Tickets waiting to be scratched (the open one, if not yet revealed, plus the queue).</summary>
        public static int Waiting(GameState s) => (s.Scratch.Active.Present && !s.Scratch.Active.Revealed ? 1 : 0) + s.Scratch.Queued.Count;

        static int PrizeFor(double roll) { int cumulative = 0; for (int i = 0; i < Prizes.Length; i++) { cumulative += Prizes[i].chance; if (roll * 100 < cumulative) return i; } return 0; }

        public static ScratchAvailability Available(GameState s, long nowMs)
        {
            var g = s.Scratch; long clock = Math.Max(g.LastClock, Math.Max(0, nowMs)), remaining = g.LastBoughtAt < 0 ? 0 : Math.Max(0, CooldownMs - (clock - g.LastBoughtAt));
            bool pending = g.Active.Present && !g.Active.Revealed, affordable = s.Credits >= Price;
            return new ScratchAvailability { Clock = clock, RemainingMs = remaining, Pending = pending, Affordable = affordable, Ready = PurchasesEnabled && remaining == 0 && !pending && affordable };
        }

        public static ScratchResult Buy(GameState s, long nowMs, IRandom rng, string operationId = null)
        {
            if (!PurchasesEnabled) return new ScratchResult { Reason = "disabled" };
            if (!s.Started) return new ScratchResult { Reason = "not-started" };
            if (nowMs < 0) return new ScratchResult { Reason = "clock" };
            if (PatrolEngine.IsReplay(s, operationId)) return new ScratchResult { Reason = "duplicate" };
            var g = s.Scratch; var a = Available(s, nowMs);
            if (a.Pending || g.Queued.Count > 0) return new ScratchResult { Reason = "pending" }; // found tickets come first, so numbers stay in order
            if (a.RemainingMs > 0) { g.LastClock = a.Clock; return new ScratchResult { Reason = "cooldown", RemainingMs = a.RemainingMs }; }
            if (!a.Affordable) return new ScratchResult { Reason = "credits" };
            double roll = rng.Next01(); if (double.IsNaN(roll) || roll < 0 || roll >= 1) return new ScratchResult { Reason = "random" };
            s.Credits -= Price; g.Bought++; g.LastBoughtAt = a.Clock; g.LastClock = a.Clock;
            g.Active = new ScratchTicket { Present = true, Number = g.Bought + g.Found, PrizeIndex = PrizeFor(roll) };
            PatrolEngine.Commit(s, operationId);
            return new ScratchResult { Ok = true, Number = g.Active.Number };
        }

        /// <summary>Reports foil cells the player has scratched (0..383). Reaching 40% reveals the ticket and pays its prize once.</summary>
        public static ScratchResult Scratch(GameState s, IEnumerable<int> cells)
        {
            var g = s.Scratch; var t = g.Active;
            if (!t.Present || t.Revealed) return new ScratchResult { Reason = t.Present ? "revealed" : "no-ticket" };
            var list = cells?.ToList();
            if (list == null || list.Count > Cells || list.Any(c => c < 0 || c >= Cells)) return new ScratchResult { Reason = "cells" };
            var merged = t.Cells.Concat(list).Distinct().OrderBy(c => c).ToList(); bool changed = merged.Count != t.Cells.Count; t.Cells = merged;
            bool revealed = t.Cells.Count >= RevealCells;
            // Two tickets for the same piece can be queued before either is scratched. The second then pays the same
            // 5 credits an already-owned piece pays at pickup (Unity choice; the web game paid nothing here).
            if (revealed && !string.IsNullOrEmpty(t.HolidayPrize) && !Holiday.Missing(s, t.HolidayPrize)) { t.HolidayPrize = ""; t.PrizeIndex = Holiday.OwnedPrizeIndex; }
            int credits = revealed ? Prizes[t.PrizeIndex].credits : 0;
            string clothing = null; List<string> parts = null;
            if (revealed)
            {
                t.Revealed = true; g.Counts[t.PrizeIndex]++; s.Credits += credits;
                if (!string.IsNullOrEmpty(t.HolidayPrize)) { clothing = t.HolidayPrize; parts = Holiday.Award(s, clothing).Added; }
            }
            if (changed) s.Revision++;
            return new ScratchResult { Ok = true, Changed = changed, NewlyRevealed = revealed, Credits = credits, Number = t.Number, Progress = Math.Min(1, t.Cells.Count / (float)RevealCells), HolidayPrize = clothing, NewParts = parts };
        }

        public static ScratchResult Reveal(GameState s) => Scratch(s, Enumerable.Range(0, Cells));

        /// <summary>Bootman picks a dropped ticket up from the ground in the lot he is in. Its prize is fixed now.</summary>
        public static ScratchResult Pickup(GameState s, int dropId, IRandom rng, string operationId = null)
        {
            if (!s.Started) return new ScratchResult { Reason = "not-started" };
            var drops = s.TicketDrops; var drop = drops.Ground.FirstOrDefault(d => d.Id == dropId);
            if (drop == null || drop.Area != s.Area) return new ScratchResult { Reason = "missing" };
            if (PatrolEngine.IsReplay(s, operationId)) return new ScratchResult { Reason = "duplicate" };
            double roll = rng.Next01(); if (double.IsNaN(roll) || roll < 0 || roll >= 1) return new ScratchResult { Reason = "random" };
            var g = s.Scratch; g.Found++; int number = g.Bought + g.Found, prize = PrizeFor(roll);
            // Clothing replaces half of the no-prize band. Once Bootman owns it, the same roll pays 5 credits instead.
            string holiday = Holiday.TicketPrize(roll); bool missing = holiday != null && Holiday.Missing(s, holiday);
            if (holiday != null && !missing) prize = Holiday.OwnedPrizeIndex;
            string clothing = missing ? holiday : "";
            if (!g.Active.Present || g.Active.Revealed && g.Queued.Count == 0) g.Active = new ScratchTicket { Present = true, Number = number, PrizeIndex = prize, HolidayPrize = clothing };
            else g.Queued.Add(new ScratchQueued { Number = number, PrizeIndex = prize, HolidayPrize = clothing });
            drops.Ground.Remove(drop); drops.Picked++;
            PatrolEngine.Commit(s, operationId);
            return new ScratchResult { Ok = true, Number = number };
        }

        public static ScratchResult OpenNext(GameState s)
        {
            var g = s.Scratch; if (g.Active.Present && !g.Active.Revealed) return new ScratchResult { Reason = "pending" };
            if (g.Queued.Count == 0) return new ScratchResult { Reason = "empty" };
            var t = g.Queued[0]; g.Queued.RemoveAt(0); g.Active = new ScratchTicket { Present = true, Number = t.Number, PrizeIndex = t.PrizeIndex, HolidayPrize = t.HolidayPrize }; s.Revision++;
            return new ScratchResult { Ok = true, Number = t.Number };
        }

        internal static string Validate(GameState s)
        {
            var g = s.Scratch;
            if (g == null || g.Counts == null || g.Queued == null || g.Active == null || g.Active.Cells == null || g.Counts.Count != Prizes.Length || g.Counts.Any(c => c < 0) || g.Bought < 0 || g.Found < 0 || g.LastClock < 0 || g.Bought > 10_000_000 || g.Found > 10_000_000) return "scratch";
            long total = (long)g.Bought + g.Found, claimed = g.Counts.Sum(c => (long)c); if (claimed > total) return "scratch";
            if (g.Bought == 0) { if (g.LastBoughtAt != -1 || g.LastClock != 0) return "scratch clock"; }
            else if (g.LastBoughtAt < 0 || g.LastBoughtAt > g.LastClock || g.LastBoughtAt < (g.Bought - 1) * CooldownMs) return "scratch clock";
            var t = g.Active;
            if (total == 0) return claimed != 0 || t.Present || g.Queued.Count > 0 ? "scratch" : null;
            bool ClothingOk(string id, int prizeIndex) => string.IsNullOrEmpty(id) || Holiday.Prize(id) != null && prizeIndex == 0;
            if (!t.Present || t.Number < 1 || t.Number > total || t.PrizeIndex < 0 || t.PrizeIndex >= Prizes.Length || t.Cells.Count > Cells || !ClothingOk(t.HolidayPrize, t.PrizeIndex)) return "scratch ticket";
            if (t.Revealed && !string.IsNullOrEmpty(t.HolidayPrize) && Holiday.Missing(s, t.HolidayPrize)) return "scratch ticket"; // a revealed clothing ticket has been granted
            for (int i = 0; i < t.Cells.Count; i++) if (t.Cells[i] < 0 || t.Cells[i] >= Cells || i > 0 && t.Cells[i] <= t.Cells[i - 1]) return "scratch cells";
            if (t.Revealed ? claimed != t.Number || t.Cells.Count < RevealCells || g.Counts[t.PrizeIndex] == 0 : claimed != t.Number - 1 || t.Cells.Count >= RevealCells) return "scratch ticket";
            if (g.Queued.Count != total - t.Number) return "scratch queue";
            for (int i = 0; i < g.Queued.Count; i++) { var q = g.Queued[i]; if (q == null || q.Number != t.Number + i + 1 || q.PrizeIndex < 0 || q.PrizeIndex >= Prizes.Length || !ClothingOk(q.HolidayPrize, q.PrizeIndex)) return "scratch queue"; }
            return null;
        }
    }

    // ====================================================================== Ticket drops

    [Serializable] public class TicketDrop { public int Id; public string Area = FrontLot.AreaId; public string SlotId = ""; public float X, Z; }

    [Serializable]
    public class TicketDropState
    {
        public int Booted, Earned, Picked, LastAt; public int NextAt = TicketDrops.Min;
        public List<TicketDrop> Ground = new List<TicketDrop>();
    }

    /// <summary>
    /// Scratch tickets dropped on the ground, from reference-web/dist/ticket-drops.js (release 83) with Chris's rarity
    /// change of 2026-12-09. A booted car (two clamps still count as one car) sometimes leaves a free ticket 3 m
    /// behind it, to be picked up with ScratchTickets.Pickup. The first ticket falls at the 5th booted car; the next
    /// three come 10 to 15 booted cars apart; after that, 15 to 20 apart. (The web game used 5 to 10 throughout.)
    /// The web game drew the gap with the browser's random source; here it is a fixed hash of the car and the count
    /// so that an install never needs a random source and replays the same way.
    /// </summary>
    public static class TicketDrops
    {
        public const int Min = 5;                 // booted cars before the first ticket
        public const int EarlyTickets = 3;        // tickets 2-4 use the early gap
        public const int EarlyMin = 10, EarlyMax = 15, LateMin = 15, LateMax = 20;

        /// <summary>Smallest and largest number of booted cars between ticket number `earned` and the next one.</summary>
        public static (int min, int max) GapAfter(int earned) => earned <= EarlyTickets ? (EarlyMin, EarlyMax) : (LateMin, LateMax);
        static long LatestAt(int earned) => Min + (long)EarlyMax * Math.Min(earned - 1, EarlyTickets) + (long)LateMax * Math.Max(0, earned - 1 - EarlyTickets);
        const float Ahead = 3f; // metres from the car's centre; the ticket lies behind the car, on the aisle side of a nose-in bay

        static double Hash(string text) { uint h = 2166136261; unchecked { foreach (char c in text) { h ^= c; h *= 16777619; } h ^= h >> 15; h *= 2246822519; h ^= h >> 13; } return h / 4294967296.0; }

        internal static TicketDrop RecordBoot(GameState s, Job job)
        {
            var d = s.TicketDrops; d.Booted++; if (d.Booted < d.NextAt) return null;
            var slot = Lots.Get(job.SlotId); double heading = slot.HeadingDeg * Math.PI / 180;
            var drop = new TicketDrop { Id = ++d.Earned, Area = slot.Area, SlotId = slot.Id, X = slot.X - (float)Math.Sin(heading) * Ahead, Z = slot.Z - (float)Math.Cos(heading) * Ahead };
            d.Ground.Add(drop); d.LastAt = d.Booted;
            var gap = GapAfter(d.Earned);
            d.NextAt = d.Booted + gap.min + (int)Math.Floor(Hash("ticket:" + job.Vehicle.Serial + ":" + d.Booted) * (gap.max - gap.min + 1));
            return drop;
        }

        /// <summary>Tickets lying in a lot (default: the lot Bootman is in).</summary>
        public static List<TicketDrop> In(GameState s, string area = null) => s.TicketDrops.Ground.Where(d => d.Area == (area ?? s.Area)).ToList();

        internal static string Validate(GameState s)
        {
            var d = s.TicketDrops;
            if (d == null || d.Ground == null || d.Booted < 0 || d.Earned < 0 || d.Picked < 0 || d.LastAt < 0 || d.Booted > s.Community.TotalBooted || d.Picked != s.Scratch.Found || d.Picked > d.Earned || d.Ground.Count != d.Earned - d.Picked || d.LastAt > d.Booted || d.Booted >= d.NextAt) return "ticket drops";
            if (d.Earned == 0) { if (d.LastAt != 0 || d.NextAt != Min) return "ticket drops"; }
            // Lower bounds stay at the old 5-car pace so saves made before the rarity change still load.
            else if (d.LastAt < (long)d.Earned * Min || d.LastAt > LatestAt(d.Earned) || d.NextAt - d.LastAt < Min || d.NextAt - d.LastAt > GapAfter(d.Earned).max) return "ticket drops";
            var ids = new HashSet<int>();
            foreach (var g in d.Ground)
            {
                var slot = g == null ? null : Lots.Get(g.SlotId);
                if (slot == null || g.Id < 1 || g.Id > d.Earned || !ids.Add(g.Id) || slot.Area != g.Area || float.IsNaN(g.X) || float.IsNaN(g.Z) || Math.Abs(g.X - slot.X) > Ahead + .01f || Math.Abs(g.Z - slot.Z) > Ahead + .01f) return "ticket drop";
            }
            return null;
        }
    }

    // ====================================================================== The lot cat

    public struct CatStage { public string Id; public float Seconds; public string Message; }
    public struct CatFrame { public string Stage; public float Progress; public string Message; public bool Complete; }
    public struct CatTiming { public float Approach, ToHide, WalkAway, RunAway; public static CatTiming Default => new CatTiming { Approach = 2, ToHide = 2, WalkAway = 3, RunAway = 2 }; }

    /// <summary>
    /// The lot cat, ported from reference-web/dist/cat.js (release 83). Tapping the cat picks one of three reactions
    /// at random: friendly (it rubs against Bootman's leg), feisty (it chases him round the lot for ten seconds and
    /// onto the roof of his own car) or shy (it hides under the company car for three seconds). Nothing is saved and
    /// no money moves; these are the timings and captions for presentation. Walking times depend on distance and are
    /// passed in as CatTiming.
    /// </summary>
    public static class Cat
    {
        public static readonly string[] Reactions = { "friendly", "feisty", "shy" };
        public const float ChaseSeconds = 10, RoofWaitSeconds = 2;

        public static string Choose(IRandom rng) => Reactions[Math.Min(Reactions.Length - 1, (int)Math.Floor(Math.Max(0, Math.Min(1, rng.Next01())) * Reactions.Length))];

        static CatStage St(string id, float seconds, string message) => new CatStage { Id = id, Seconds = seconds, Message = message };

        public static CatStage[] Stages(string reaction, CatTiming? timing = null)
        {
            var t = timing ?? CatTiming.Default;
            var approach = St("approach", t.Approach, reaction == "friendly" ? "The cat is coming over to say hello." : "The cat has spotted Bootman.");
            if (reaction == "shy") return new[] { St("toHide", t.ToHide, "The cat runs toward your hatchback."), St("tuck", .45f, "The cat slips under your car."), St("hide", 3, "Hiding under your hatchback for three seconds."),
                St("emerge", .45f, "The cat comes back out."), St("walkAway", t.WalkAway, "The cat strolls away as if nothing happened.") };
            if (reaction == "feisty") return new[] { approach, St("hiss", .7f, "Hiss! Bootman had better run."), St("chase", ChaseSeconds, "Ten seconds of panic! Around the lot and between the cars, hands in the air!"),
                St("climb", 1.1f, "Bootman scrambles onto the roof of his own hatchback!"), St("roofWait", RoofWaitSeconds, "Two seconds on the roof. Nice kitty... nice kitty..."),
                St("climbDown", 1.1f, "The cat is walking away. Bootman climbs down to get back to work."), St("walkAway", t.WalkAway, "Back to patrol while the tiny parking supervisor strolls away.") };
            return new[] { approach, St("rub", 3, "Prrrr... The cat rubs against your leg."), St("runAway", t.RunAway, "One last purr, then off it goes!") };
        }

        public static float Duration(string reaction, CatTiming? timing = null) => Stages(reaction, timing).Sum(x => x.Seconds);

        public static CatFrame Frame(float elapsed, string reaction, CatTiming? timing = null)
        {
            float time = float.IsNaN(elapsed) || float.IsInfinity(elapsed) ? 0 : Math.Max(0, elapsed), start = 0; var stages = Stages(reaction, timing);
            foreach (var st in stages) { if (time < start + st.Seconds) return new CatFrame { Stage = st.Id, Progress = Math.Max(0, Math.Min(1, (time - start) / st.Seconds)), Message = st.Message }; start += st.Seconds; }
            var last = stages[stages.Length - 1]; return new CatFrame { Stage = last.Id, Progress = 1, Message = last.Message, Complete = true };
        }
    }
}
