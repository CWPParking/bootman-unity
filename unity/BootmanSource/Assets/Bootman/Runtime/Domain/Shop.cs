using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Town lots from areas.js. Only the front lot is playable in Unity so far; the rest are progression data.</summary>
    public sealed class AreaDef
    {
        public readonly string Id, Name; public readonly int Level, Capacity; public readonly bool Expansion;
        public AreaDef(string id, string name, int level, int capacity, bool expansion = false) { Id = id; Name = name; Level = level; Capacity = capacity; Expansion = expansion; }
        public string Property => Businesses.ForArea(Id);
        public string Detail => Property + " · " + Name;
    }

    public static class Areas
    {
        public static readonly AreaDef[] Core =
        {
            new AreaDef("front", "Front lot", 1, 10), new AreaDef("courtyard", "Courtyard lot", 1, 10),
            new AreaDef("service", "Rear lot", 1, 20), new AreaDef("market", "Market lot", 2, 8),
        };
        public static AreaDef Get(string id) { foreach (var a in Core) if (a.Id == id) return a; return null; }
    }

    public sealed class ShopItem
    {
        public readonly string Id, Name, Kind, Description, Requires; public readonly int Price, MinLevel, MinCollections;
        public ShopItem(string id, string name, int price, string kind, string description, int minLevel = 1, int minCollections = 0, string requires = null)
        { Id = id; Name = name; Price = price; Kind = kind; Description = description; MinLevel = minLevel; MinCollections = minCollections; Requires = requires; }
    }

    [Serializable] public class SceneryOwned { public string Area; public string Id; }

    [Serializable]
    public class EnergyState
    {
        public List<long> Purchases = new List<long>();   // wall-clock ms of each energy drink bought
        public int BootsRemaining, CollectionsRemaining; public long LastClock;
    }

    [Serializable]
    public class ShopState
    {
        public List<string> Owned = new List<string>();   // equipment, cosmetic and lot item ids
        public List<SceneryOwned> Scenery = new List<SceneryOwned>();
        public string Uniform = "navy"; public bool Decal; public string DecalColor = "red";
        public bool Level2Announced;
        public string EnergyIntro = "unseen";              // unseen | pending | purchased | declined
        public EnergyState Energy = new EnergyState();
        public HolidayWardrobe Holiday = new HolidayWardrobe();
        public bool OwnsScenery(string area, string id) { foreach (var x in Scenery) if (x.Area == area && x.Id == id) return true; return false; }
    }

    /// <summary>Paid entitlement applied after the backend verifies it (fast-pass.js). Never set from client input alone.</summary>
    [Serializable]
    public class FastPassState { public bool Active; public string GrantId = ""; public int Funding; }

    public struct ShopResult
    {
        public bool Ok; public string Reason; public long NextAt; public ShopItem Item;
        public static ShopResult Fail(string reason, long nextAt = 0) => new ShopResult { Reason = reason, NextAt = nextAt };
    }

    public struct EnergyAvailability { public long Clock; public int Remaining; public long NextAt; }
    public enum SpeedKind { Patrol, Installation, Collection }
    public struct SpeedProfile { public double WalkSpeed, WorkSpeed, VanSpeed; }
    public struct ProgressionInfo { public int Target, Collections, Level; public double Progress; public bool Qualified; }

    /// <summary>
    /// Shop, lot access, cosmetics, energy boost and level progression, ported from reference-web/dist/shop.js and
    /// shop-config.js (release 83). Prices are integer tenths. Every purchase either commits completely (credits,
    /// ownership, revision, operation id) or changes nothing.
    /// </summary>
    public static class ShopRules
    {
        public const int EnergyDailyLimit = 2;
        public const long EnergyWindowMs = 24L * 60 * 60 * 1000;
        public const int EnergyJobs = 5;
        public const int EnergyIntroCollections = 15;
        public const int FastPassCredits = 50000;
        public const int FastPassLevel = 3;
        public static readonly string[] Uniforms = { "navy", "forest", "burgundy" };
        public static readonly string[] DecalColors = { "red", "blue", "green" };

        public static readonly ShopItem[] Items =
        {
            new ShopItem("shoes", "Comfortable work shoes", 1500, "equipment", "Walk 10% faster during normal patrol work."),
            new ShopItem("toolkit", "Professional boot toolkit", 2250, "equipment", "Install and remove boots 15% faster."),
            new ShopItem("courtyard", "Courtyard lot access", 0, "lot", "Unlock the " + Businesses.CourtyardPharmacy + " 10-space lot for free after 10 paid collections.", minCollections: Rules.CourtyardCollections),
            new ShopItem("service", "Rear lot access", 1500, "lot", "Open the " + Businesses.RedDoor + "’s 20-space restaurant lot.", requires: "courtyard"),
            new ShopItem("market", "Corner Market lot access", 3000, "lot", "Expand to the 8-space " + Businesses.MarketGrocer + " lot for 300 credits in Level 2.", minLevel: 2, requires: "service"),
            new ShopItem("uniform", "Uniform colors", 750, "cosmetic", "Choose a forest-green or burgundy uniform shirt."),
            new ShopItem("decal", "Company-car decal", 1500, "cosmetic", "Choose red, blue, or green racing stripes. One purchase unlocks all three."),
            new ShopItem("pinwheels", "Colorful pinwheels", 250, "scenery", "Three bright pinwheels spin beside this lot."),
            new ShopItem("flowers", "Flower garden", 500, "scenery", "A colorful raised flower bed beside this lot."),
            new ShopItem("birdfeeder", "Bird feeder", 500, "scenery", "A little feeder with two visiting birds."),
            new ShopItem("ducks", "Pond ducks", 1000, "scenery", "Two ducks paddle around this lot’s pond."),
            // Source item id is "xs" (a real energy-drink brand in the web game); shown under the original name from docs/DECISIONS.md #14.
            new ShopItem("xs", "Summit Charge", 150, "boost", "2× walking; 2× work for your next 5 booted cars and 5 collections."),
        };

        public static ShopItem Item(string id) { foreach (var i in Items) if (i.Id == id) return i; return null; }

        public static int LevelFor(GameState s) => s.FastPass.Active ? Math.Max(FastPassLevel, Rules.LevelForCollections(s.Paid)) : Rules.LevelForCollections(s.Paid);

        public static bool LotUnlocked(GameState s, string area)
        {
            if (Areas.Get(area) == null) return false;
            if (s.FastPass.Active || area == "front") return true;
            bool owned = s.Shop.Owned.Contains(area);
            return area == "courtyard" && (s.Paid >= Rules.CourtyardCollections || owned) || area == "service" && owned || area == "market" && s.Level >= 2 && owned;
        }

        public static bool Owns(GameState s, string id, string area = FrontLot.AreaId)
        {
            var item = Item(id); if (item == null) return false;
            return item.Kind == "scenery" ? s.Shop.OwnsScenery(area, id) : item.Kind == "lot" ? LotUnlocked(s, id) : s.Shop.Owned.Contains(id);
        }

        public static int Spending(ShopState shop) =>
            shop.Owned.Sum(id => Item(id)?.Price ?? 0) + shop.Scenery.Sum(x => Item(x.Id)?.Price ?? 0) + shop.Energy.Purchases.Count * Item("xs").Price;

        public static EnergyAvailability EnergyAvailable(GameState s, long nowMs)
        {
            var e = s.Shop.Energy; long clock = Math.Max(e.LastClock, Math.Max(0, nowMs));
            var recent = e.Purchases.Where(at => clock - at < EnergyWindowMs).ToList();
            return new EnergyAvailability { Clock = clock, Remaining = Math.Max(0, EnergyDailyLimit - recent.Count), NextAt = recent.Count >= EnergyDailyLimit ? recent[0] + EnergyWindowMs : 0 };
        }

        public static ShopResult Purchase(GameState s, string id, long nowMs, string area = FrontLot.AreaId, string operationId = null)
        {
            var item = Item(id); if (item == null) return ShopResult.Fail("unavailable");
            if (PatrolEngine.IsReplay(s, operationId)) return ShopResult.Fail("duplicate");
            if (s.Level < item.MinLevel) return ShopResult.Fail("level");
            if (item.MinCollections > 0 && s.Paid < item.MinCollections && !LotUnlocked(s, id)) return ShopResult.Fail("collections");
            if (item.Kind == "scenery" && !LotUnlocked(s, area)) return ShopResult.Fail("lot");
            if (item.Requires != null && !LotUnlocked(s, item.Requires)) return ShopResult.Fail("prerequisite");
            if (item.Kind != "boost" && Owns(s, id, area)) return ShopResult.Fail("owned");
            EnergyAvailability energy = default;
            if (item.Kind == "boost") { energy = EnergyAvailable(s, nowMs); if (energy.Remaining == 0) return ShopResult.Fail("daily-limit", energy.NextAt); }
            if (s.Credits < item.Price) return ShopResult.Fail("credits");
            s.Credits -= item.Price;
            if (item.Kind == "scenery") s.Shop.Scenery.Add(new SceneryOwned { Area = area, Id = id });
            else if (item.Kind == "boost")
            {
                var e = s.Shop.Energy; e.Purchases.Add(energy.Clock); e.LastClock = energy.Clock;
                e.BootsRemaining += EnergyJobs; e.CollectionsRemaining += EnergyJobs;
            }
            else
            {
                s.Shop.Owned.Add(id);
                if (id == "uniform") s.Shop.Uniform = "forest";
                if (id == "decal") s.Shop.Decal = true;
            }
            PatrolEngine.Commit(s, operationId);
            return new ShopResult { Ok = true, Item = item };
        }

        /// <summary>Navy is Bootman's canonical uniform and the default; other shirts need the cosmetic purchase.</summary>
        public static bool EquipUniform(GameState s, string value)
        {
            if (!s.Shop.Owned.Contains("uniform") || Array.IndexOf(Uniforms, value) < 0) return false;
            s.Shop.Uniform = value; s.Revision++; return true;
        }

        public static bool EquipDecal(GameState s, bool on, string color = null)
        {
            if (!s.Shop.Owned.Contains("decal") || color != null && Array.IndexOf(DecalColors, color) < 0) return false;
            if (color != null) { s.Shop.DecalColor = color; on = true; }
            s.Shop.Decal = on; s.Revision++; return true;
        }

        /// <summary>Walking/working multipliers from equipment tiers and the energy boost (speedProfile in shop.js).</summary>
        public static SpeedProfile Speed(GameState s, SpeedKind kind = SpeedKind.Patrol)
        {
            var e = s.Shop.Energy; bool walkBoost = e.BootsRemaining > 0 || e.CollectionsRemaining > 0;
            bool workBoost = kind == SpeedKind.Installation ? e.BootsRemaining > 0 : kind == SpeedKind.Collection && e.CollectionsRemaining > 0;
            var gear = EquipmentRules.Performance(s); var fx = EquipmentRules.Effects(s);
            return new SpeedProfile { WalkSpeed = gear.WalkSpeed * (walkBoost ? 2 : 1), WorkSpeed = gear.WorkSpeed * fx.WorkMultiplier * (workBoost ? 2 : 1), VanSpeed = fx.VanSpeed };
        }

        /// <summary>Presentation timing for a job: apply to the distances-based timing before animating.</summary>
        public static WorkTiming Apply(WorkTiming t, SpeedProfile p) { t.WalkSpeed = (float)p.WalkSpeed; t.WorkSpeed = (float)p.WorkSpeed; return t; }

        internal static void ConsumeEnergyJob(GameState s, SpeedKind kind)
        {
            var e = s.Shop.Energy;
            if (kind == SpeedKind.Installation) { if (e.BootsRemaining > 0) e.BootsRemaining--; }
            else if (e.CollectionsRemaining > 0) e.CollectionsRemaining--;
        }

        // One onboarding offer after 15 paid collections; buying uses the normal price and daily quota.
        public static bool EnergyIntroAvailable(GameState s) => s.Started && s.Paid >= EnergyIntroCollections && (s.Shop.EnergyIntro == "unseen" || s.Shop.EnergyIntro == "pending");
        public static bool OpenEnergyIntro(GameState s) { if (!EnergyIntroAvailable(s)) return false; s.Shop.EnergyIntro = "pending"; s.Revision++; return true; }
        public static bool ResolveEnergyIntro(GameState s, bool accept, long nowMs)
        {
            if (s.Shop.EnergyIntro != "pending" || !EnergyIntroAvailable(s)) return false;
            if (accept && !Purchase(s, "xs", nowMs).Ok) return false;
            s.Shop.EnergyIntro = accept ? "purchased" : "declined"; s.Revision++; return true;
        }

        public static ProgressionInfo Progression(GameState s) => new ProgressionInfo
        {
            Target = Rules.LevelTwoCollections, Collections = s.Paid, Level = s.Level,
            Progress = s.FastPass.Active ? 1 : Math.Min(1, s.Paid / (double)Rules.LevelTwoCollections),
            Qualified = s.FastPass.Active || s.Paid >= Rules.LevelTwoCollections,
        };

        /// <summary>Call once when the Level 2 banner has been shown.</summary>
        public static bool AnnounceLevelTwo(GameState s) { if (s.Level < 2 || s.Shop.Level2Announced) return false; s.Shop.Level2Announced = true; s.Revision++; return true; }

        /// <summary>
        /// Applies a server-verified Fast Pass grant exactly once: 5,000 credits, Level 3 access and Alex hired at no cost.
        /// Returns the credits added (0 when this save already holds a grant). Unlike the web game Alex is not sent to
        /// patrol a lot on his own, because the other lots are not built in Unity yet.
        /// </summary>
        public static int ApplyFastPass(GameState s, string grantId)
        {
            if (string.IsNullOrWhiteSpace(grantId) || grantId.Length > 200 || grantId.Trim() != grantId) return -1;
            if (s.FastPass.Active) return 0;
            s.FastPass = new FastPassState { Active = true, GrantId = grantId, Funding = FastPassCredits };
            s.Credits += FastPassCredits; s.Level = LevelFor(s); s.Shop.Level2Announced = true;
            if (!s.Rookie.Hired) { s.Rookie.Hired = true; s.Rookie.InvestCost = 0; s.Rookie.Borrowed = 0; }
            s.Rookie.Level3Announced = true;
            PatrolEngine.Commit(s, "grant:fast-pass:" + grantId);
            return FastPassCredits;
        }

        internal static string Validate(GameState s)
        {
            var shop = s.Shop; if (shop == null || shop.Owned == null || shop.Scenery == null || shop.Energy == null || shop.Energy.Purchases == null) return "shop";
            if (shop.Owned.Distinct().Count() != shop.Owned.Count) return "shop owned";
            foreach (var id in shop.Owned) { var k = Item(id)?.Kind; if (k != "equipment" && k != "cosmetic" && k != "lot") return "shop item"; }
            if (shop.Level2Announced && s.Level < 2) return "shop level";
            if (shop.Owned.Contains("market") && (s.Level < 2 || !LotUnlocked(s, "service"))) return "shop market";
            if (shop.Owned.Contains("service") && !LotUnlocked(s, "courtyard")) return "shop service";
            if (shop.Owned.Contains("courtyard") && s.Paid < Rules.CourtyardCollections && !s.FastPass.Active) return "shop courtyard";
            var seen = new HashSet<string>();
            foreach (var x in shop.Scenery) if (x == null || Item(x.Id)?.Kind != "scenery" || !LotUnlocked(s, x.Area) || !seen.Add(x.Area + ":" + x.Id)) return "shop scenery";
            if (Array.IndexOf(Uniforms, shop.Uniform) < 0 || shop.Uniform != "navy" && !shop.Owned.Contains("uniform")) return "shop uniform";
            if (shop.Decal && !shop.Owned.Contains("decal") || Array.IndexOf(DecalColors, shop.DecalColor) < 0) return "shop decal";
            if (Array.IndexOf(new[] { "unseen", "pending", "purchased", "declined" }, shop.EnergyIntro) < 0 || shop.EnergyIntro != "unseen" && s.Paid < EnergyIntroCollections) return "shop intro";
            var e = shop.Energy; int max = e.Purchases.Count * EnergyJobs;
            if (e.Purchases.Count > 10000 || e.LastClock < 0 || e.BootsRemaining < 0 || e.CollectionsRemaining < 0 || e.BootsRemaining > max || e.CollectionsRemaining > max) return "shop energy";
            if (shop.EnergyIntro == "purchased" && e.Purchases.Count == 0) return "shop intro";
            for (int i = 0; i < e.Purchases.Count; i++)
            {
                long at = e.Purchases[i];
                if (at < 0 || at > e.LastClock || i > 0 && at < e.Purchases[i - 1] || i >= EnergyDailyLimit && at - e.Purchases[i - EnergyDailyLimit] < EnergyWindowMs) return "shop energy clock";
            }
            var fp = s.FastPass; if (fp == null) return "fast pass";
            if (fp.Active ? string.IsNullOrWhiteSpace(fp.GrantId) || fp.Funding != FastPassCredits : fp.Funding != 0 || !string.IsNullOrEmpty(fp.GrantId)) return "fast pass";
            return null;
        }
    }
}
