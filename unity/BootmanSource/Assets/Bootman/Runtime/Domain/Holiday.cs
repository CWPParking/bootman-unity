using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Holiday costume pieces Bootman owns and which of them he has chosen to wear.</summary>
    [Serializable]
    public class HolidayWardrobe { public List<string> Unlocked = new List<string>(); public List<string> Equipped = new List<string>(); }

    public sealed class HolidayPrize
    {
        public readonly string Id, Name; public readonly int Chance; // chance in percent of all found tickets
        public HolidayPrize(string id, string name, int chance) { Id = id; Name = name; Chance = chance; }
    }

    public struct HolidayAward { public bool Ok, AlreadyOwned; public List<string> Added; }

    /// <summary>
    /// Holiday costume prizes, ported from reference-web/dist/holiday-costume.js (release 83). A quarter of FOUND
    /// scratch tickets carry clothing instead of "no prize": hat, boots, coat and pants at 6% each and the complete
    /// costume at 1% (rolls 0.25 to 0.50; credit prizes keep their own odds). The prize is fixed at pickup and granted
    /// when the ticket is revealed. If Bootman already owns what the roll would give (at pickup, or by the time a
    /// queued ticket is revealed), the ticket pays 5 credits instead. Pieces are kept forever and can be marked as worn one by one. Per docs/GAME_REQUIREMENTS.md the
    /// approved navy uniform is not replaced in the world: Equipped is stored for wardrobe previews and collectibles,
    /// and presentation decides where (if anywhere) it shows.
    /// </summary>
    public static class Holiday
    {
        public const string Full = "full", None = "none";
        public const int OwnedPrizeIndex = 3; // 5 credits, paid when the clothing is already owned
        public static readonly HolidayPrize[] Parts =
        {
            new HolidayPrize("hat", "Santa hat", 6), new HolidayPrize("shoes", "Santa boots", 6),
            new HolidayPrize("shirt", "Santa coat", 6), new HolidayPrize("pants", "Santa pants", 6),
        };
        public static readonly HolidayPrize[] Prizes = Parts.Concat(new[] { new HolidayPrize(Full, "Complete Santa costume", 1) }).ToArray();

        public static bool IsPart(string id) => Parts.Any(p => p.Id == id);
        public static HolidayPrize Prize(string id) => Prizes.FirstOrDefault(p => p.Id == id);
        public static bool Complete(GameState s) => s.Shop.Holiday.Unlocked.Count == Parts.Length;

        /// <summary>The clothing a found ticket's roll stands for, or null (rolls below 0.25 or from 0.50 up).</summary>
        public static string TicketPrize(double roll)
        {
            if (double.IsNaN(roll) || roll < .25 || roll >= .5) return null;
            double edge = .25; foreach (var p in Prizes) { edge += p.Chance / 100.0; if (roll < edge - 1e-12) return p.Id; }
            return Full;
        }

        /// <summary>Would this prize give Bootman anything he does not own yet?</summary>
        public static bool Missing(GameState s, string id) => id == Full ? Parts.Any(p => !s.Shop.Holiday.Unlocked.Contains(p.Id)) : IsPart(id) && !s.Shop.Holiday.Unlocked.Contains(id);

        /// <summary>Gives a piece (or all four). New pieces are also marked as worn, as in the web game.</summary>
        public static HolidayAward Award(GameState s, string id)
        {
            if (id != Full && !IsPart(id)) return new HolidayAward { Added = new List<string>() };
            var w = s.Shop.Holiday; var added = (id == Full ? Parts.Select(p => p.Id) : new[] { id }).Where(p => !w.Unlocked.Contains(p)).ToList();
            foreach (var part in added) { w.Unlocked.Add(part); w.Equipped.Add(part); }
            if (added.Count > 0) s.Revision++;
            return new HolidayAward { Ok = true, Added = added, AlreadyOwned = added.Count == 0 };
        }

        /// <summary>The welcome promotion's first spin: the complete costume, once. Call only for a verified entitlement.</summary>
        public static bool GrantWelcomeCostume(GameState s) => Award(s, Full).Added.Count > 0;

        /// <summary>Toggles one owned piece, or "full" (all four, only when all are owned) or "none" (back to the work uniform).</summary>
        public static bool Equip(GameState s, string id)
        {
            var w = s.Shop.Holiday;
            if (id == Full) { if (!Complete(s)) return false; w.Equipped = Parts.Select(p => p.Id).ToList(); }
            else if (id == None) w.Equipped = new List<string>();
            else if (!w.Unlocked.Contains(id)) return false;
            else if (!w.Equipped.Remove(id)) w.Equipped.Add(id);
            s.Revision++; return true;
        }

        internal static string Validate(GameState s)
        {
            var w = s.Shop.Holiday; if (w == null || w.Unlocked == null || w.Equipped == null) return "holiday";
            if (w.Unlocked.Distinct().Count() != w.Unlocked.Count || w.Equipped.Distinct().Count() != w.Equipped.Count || w.Unlocked.Any(p => !IsPart(p)) || w.Equipped.Any(p => !w.Unlocked.Contains(p))) return "holiday";
            return null;
        }
    }
}
