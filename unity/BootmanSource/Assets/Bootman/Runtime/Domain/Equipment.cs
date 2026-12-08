using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>One equipment item definition. Prices are integer tenths of a credit (1500 = 150 credits).</summary>
    public sealed class EquipmentItem
    {
        public readonly string Id, Name, Description, Category; public readonly int BasePrice; public readonly string[] Owners;
        public EquipmentItem(string id, string name, int basePrice, string description, string category, params string[] owners)
        { Id = id; Name = name; BasePrice = basePrice; Description = description; Category = category; Owners = owners.Length == 0 ? new[] { EquipmentRules.Bootman } : owners; }
    }

    [Serializable]
    public class EquipmentEntry
    {
        public string Owner; public string Id; public int Tier;
        public int PendingTier;                 // 0 = no upgrade running
        public long StartedAt, ReadyAt;         // wall-clock milliseconds, only meaningful while PendingTier > 0
        public bool Pending => PendingTier > 0;
    }

    [Serializable]
    public class EquipmentState
    {
        public int Spent; public long LastClock;
        public List<EquipmentEntry> Entries = new List<EquipmentEntry>();
        public EquipmentEntry Entry(string owner, string id) { foreach (var e in Entries) if (e.Owner == owner && e.Id == id) return e; return null; }
    }

    [Serializable]
    public class UpgradeRewards { public int JokeTips, LuckyTips, JokeCursor, Calmed; }

    public struct EquipmentQuote { public int Price; public long DurationMs; }
    public struct GearPerformance { public double WalkSpeed, WorkSpeed; }

    public struct EquipmentEffects
    {
        public double CalmChance, JokeTipChance, LuckTipChance, InspectSpeed, NightInspectSpeed, ApartmentCollectionVisibility,
            VanSpeed, WorkMultiplier, RecoverySpeed, Recognition, CallReminderSeconds;
    }

    public sealed class EquipmentStatus
    {
        public string Id, Owner, Reason; public int Tier, NextTier, MaxTier, PurchasePrice, UpgradePrice;
        public bool Owned, Pending, CanBuy, CanUpgrade; public long UpgradeDurationMs, RemainingMs; public double Progress, Gain, NextGain;
    }

    public struct EquipmentResult
    {
        public bool Ok; public string Reason; public int Tier, Price; public long DurationMs, ReadyAt;
        public static EquipmentResult Fail(string reason) => new EquipmentResult { Reason = reason };
    }

    public struct CompletedUpgrade { public string Owner, Id; public int Tier; }

    /// <summary>
    /// Equipment purchases and timed tier upgrades, ported from reference-web/dist/equipment-upgrades.js and
    /// upgrade-gameplay.js (release 83). Upgrade clocks use real wall time passed in by the caller (milliseconds), never
    /// the pausable simulation clock; a clock that goes backwards is ignored (LastClock only moves forward).
    /// </summary>
    public static class EquipmentRules
    {
        public const string Bootman = "bootman";
        public static readonly string[] OwnerIds = { Bootman, Alex.Id };
        public const int MaxTier = 100;
        public const double TierGain = .05;
        const long MaxClock = 8_640_000_000_000_000;

        public static readonly EquipmentItem[] Items =
        {
            new EquipmentItem("shoes", "Comfortable work shoes", 1500, "Walk 10% faster. Each upgraded tier adds another 5% to this item’s performance.", "Equipment", Bootman, Alex.Id),
            new EquipmentItem("toolkit", "Professional boot toolkit", 2250, "Install and remove boots 15% faster. Improved tiers add 5% each.", "Equipment", Bootman, Alex.Id),
            new EquipmentItem("handbook", "Customer-service handbook", 1000, "A small chance to calm an upset customer before an argument. Better tiers improve that chance.", "Personality"),
            new EquipmentItem("jokes", "Pocket joke book", 750, "Occasionally earn a 1-credit tip with a terrible dad joke. Better tiers improve the chance.", "Personality"),
            new EquipmentItem("flashlight", "Inspection flashlight", 1000, "Find apartment-community collections 10% more easily with gold highlights and larger tap markers. Also complete illuminated inspections 5% faster. The beam and trim improve with each tier.", "Equipment"),
            new EquipmentItem("trunkrack", "Organized trunk rack", 1500, "Pick up and store boots 5% faster. Each tier adds a tidier, better organized rack.", "Patrol tools"),
            new EquipmentItem("radio", "Patrol radio", 1000, "Clear call reminders arrive a little more often, making waiting collections easier to track.", "Patrol tools"),
            new EquipmentItem("gloves", "Heavy-duty work gloves", 1250, "Handle boots 3% faster. Upgraded tiers add 5% to the glove performance.", "Equipment"),
            new EquipmentItem("scanner", "Permit scanner", 1500, "Inspect permits and payments 5% faster. Better tiers improve the display and inspection speed.", "Patrol tools"),
            new EquipmentItem("confidence", "Bootman’s confidence badge", 1000, "Recover from stressful customer conversations 5% faster, with more confident finishing poses.", "Personality"),
            new EquipmentItem("training", "Rookie training clipboard", 1500, "Raise Alex’s violation awareness from 20% to 21%. Each tier improves that awareness by 5%, up to 50%.", "Training", Alex.Id),
            new EquipmentItem("bobblehead", "Lucky dashboard bobblehead", 750, "A small, capped chance of a friendly 1-credit bonus tip. Better tiers improve the chance.", "Personality"),
        };

        public static EquipmentItem Item(string id) { foreach (var i in Items) if (i.Id == id) return i; return null; }
        static bool Allowed(string owner, EquipmentItem item) => item != null && Array.IndexOf(OwnerIds, owner) >= 0 && Array.IndexOf(item.Owners, owner) >= 0;
        /// <summary>Bootman's shoes and toolkit are bought through the shop's owned list (the original two purchases).</summary>
        static bool BaseInShop(string owner, string id) => owner == Bootman && (id == "shoes" || id == "toolkit");
        static bool OwnerAllowed(GameState s, string owner) => owner == Bootman || owner == Alex.Id && s.Rookie.Hired;
        static double Growth(int tier) => Math.Pow(1 + TierGain, Math.Max(0, tier - 1));
        /// <summary>Tiers are capped by the player's level (Level 3 with a Fast Pass).</summary>
        public static int LevelCap(GameState s) => Math.Min(MaxTier, Math.Max(1, s.Level));
        static long ClockAt(EquipmentState e, long now) => Math.Max(e.LastClock, now >= 0 && now <= MaxClock ? now : 0);

        public static EquipmentState Fresh()
        {
            var e = new EquipmentState();
            foreach (var owner in OwnerIds) foreach (var item in Items) if (Allowed(owner, item))
                e.Entries.Add(new EquipmentEntry { Owner = owner, Id = item.Id, Tier = BaseInShop(owner, item.Id) ? 1 : 0 });
            return e;
        }

        /// <summary>Tier N costs basePrice x (N-1) and takes N(N-1)/2 minutes of real time.</summary>
        public static bool UpgradeQuote(string id, int targetTier, out EquipmentQuote quote)
        {
            var item = Item(id); quote = default;
            if (item == null || targetTier < 2 || targetTier > MaxTier) return false;
            quote = new EquipmentQuote { Price = item.BasePrice * (targetTier - 1), DurationMs = 60_000L * targetTier * (targetTier - 1) / 2 };
            return true;
        }

        public static int Tier(GameState s, string owner, string id)
        {
            var item = Item(id);
            if (!Allowed(owner, item) || !OwnerAllowed(s, owner)) return 0;
            if (BaseInShop(owner, id) && !s.Shop.Owned.Contains(id)) return 0;
            return s.Equipment.Entry(owner, id)?.Tier ?? 0;
        }

        public static GearPerformance Performance(GameState s, string owner = Bootman)
        {
            int shoes = Tier(s, owner, "shoes"), toolkit = Tier(s, owner, "toolkit");
            return new GearPerformance { WalkSpeed = shoes > 0 ? 1.1 * Growth(shoes) : 1, WorkSpeed = toolkit > 0 ? 1.15 * Growth(toolkit) : 1 };
        }

        public static EquipmentEffects Effects(GameState s)
        {
            int T(string id) => Tier(s, id == "training" ? Alex.Id : Bootman, id);
            double Mult(string id, double b) => T(id) > 0 ? b * Growth(T(id)) : 1;
            return new EquipmentEffects
            {
                CalmChance = T("handbook") > 0 ? Math.Min(.20, .03 * Growth(T("handbook"))) : 0,
                JokeTipChance = T("jokes") > 0 ? Math.Min(.12, .025 * Growth(T("jokes"))) : 0,
                LuckTipChance = T("bobblehead") > 0 ? Math.Min(.08, .015 * Growth(T("bobblehead"))) : 0,
                InspectSpeed = Mult("scanner", 1.05), NightInspectSpeed = Mult("flashlight", 1.05),
                ApartmentCollectionVisibility = T("flashlight") > 0 ? 1.10 : 1,
                VanSpeed = Mult("trunkrack", 1.05), WorkMultiplier = Mult("gloves", 1.03), RecoverySpeed = Mult("confidence", 1.05),
                Recognition = T("training") > 0 ? Math.Min(.50, .20 * Math.Pow(1.05, T("training"))) : .20,
                CallReminderSeconds = T("radio") > 0 ? Math.Max(5, 30 / (1.05 * Growth(T("radio")))) : 30,
            };
        }

        /// <summary>Credits spent on equipment. Bootman's first shoes/toolkit purchase is counted by the shop instead.</summary>
        public static int Spending(EquipmentState e)
        {
            int total = 0;
            foreach (var entry in e.Entries)
            {
                var item = Item(entry.Id); if (item == null) continue;
                if (!BaseInShop(entry.Owner, entry.Id) && entry.Tier > 0) total += item.BasePrice;
                total += item.BasePrice * entry.Tier * (entry.Tier - 1) / 2;
                if (entry.Pending && UpgradeQuote(entry.Id, entry.PendingTier, out var q)) total += q.Price;
            }
            return total;
        }

        public static EquipmentStatus Status(GameState s, string owner, string id, long nowMs)
        {
            var item = Item(id); if (!Allowed(owner, item)) return null;
            var entry = s.Equipment.Entry(owner, id); int tier = Tier(s, owner, id); bool owned = tier > 0, pending = entry != null && entry.Pending;
            int maxTier = LevelCap(s), nextTier = (owned ? tier : 1) + 1; bool hasQuote = UpgradeQuote(id, nextTier, out var quote);
            long clock = ClockAt(s.Equipment, nowMs), remaining = pending ? Math.Max(0, entry.ReadyAt - clock) : 0;
            string reason = null;
            if (!OwnerAllowed(s, owner)) reason = "hire"; else if (pending) reason = "upgrading"; else if (!owned) reason = "not-owned";
            else if (tier >= maxTier) reason = "level"; else if (!hasQuote || s.Credits < quote.Price) reason = "credits";
            return new EquipmentStatus
            {
                Id = id, Owner = owner, Tier = tier, Owned = owned, Pending = pending, NextTier = nextTier, MaxTier = maxTier,
                PurchasePrice = item.BasePrice, UpgradePrice = hasQuote ? quote.Price : 0, UpgradeDurationMs = hasQuote ? quote.DurationMs : 0,
                RemainingMs = remaining, Progress = pending ? Math.Max(0, Math.Min(1, 1 - remaining / (double)(entry.ReadyAt - entry.StartedAt))) : 0,
                CanBuy = !owned && !pending && OwnerAllowed(s, owner) && s.Credits >= item.BasePrice, CanUpgrade = reason == null, Reason = reason,
                Gain = owned ? Growth(tier) : 1, NextGain = Growth(owned ? tier + 1 : 1),
            };
        }

        /// <summary>Completes every upgrade whose real-time wait has passed. Safe to call every frame or on resume.</summary>
        public static List<CompletedUpgrade> FinishUpgrades(GameState s, long nowMs)
        {
            var e = s.Equipment; var done = new List<CompletedUpgrade>(); long clock = ClockAt(e, nowMs);
            bool moved = clock != e.LastClock; e.LastClock = clock;
            foreach (var entry in e.Entries)
            {
                if (!entry.Pending || clock < entry.ReadyAt) continue;
                entry.Tier = entry.PendingTier; entry.PendingTier = 0; entry.StartedAt = entry.ReadyAt = 0;
                done.Add(new CompletedUpgrade { Owner = entry.Owner, Id = entry.Id, Tier = entry.Tier });
            }
            if (done.Count > 0) s.Revision++;
            else if (moved && e.Entries.Any(x => x.Pending)) { /* clock advance alone is saved with the next commit */ }
            return done;
        }

        public static EquipmentResult Purchase(GameState s, string owner, string id, long nowMs, string operationId = null)
        {
            var item = Item(id); if (!Allowed(owner, item)) return EquipmentResult.Fail("unavailable");
            if (!OwnerAllowed(s, owner)) return EquipmentResult.Fail("hire");
            if (PatrolEngine.IsReplay(s, operationId)) return EquipmentResult.Fail("duplicate");
            FinishUpgrades(s, nowMs);
            if (Tier(s, owner, id) > 0) return EquipmentResult.Fail("owned");
            if (s.Credits < item.BasePrice) return EquipmentResult.Fail("credits");
            s.Credits -= item.BasePrice;
            if (BaseInShop(owner, id)) s.Shop.Owned.Add(id); else s.Equipment.Spent += item.BasePrice;
            s.Equipment.Entry(owner, id).Tier = 1;
            PatrolEngine.Commit(s, operationId);
            return new EquipmentResult { Ok = true, Tier = 1, Price = item.BasePrice };
        }

        /// <summary>Pays now; the tier arrives after the quoted real-time wait (FinishUpgrades).</summary>
        public static EquipmentResult StartUpgrade(GameState s, string owner, string id, long nowMs, string operationId = null)
        {
            if (!Allowed(owner, Item(id))) return EquipmentResult.Fail("unavailable");
            if (PatrolEngine.IsReplay(s, operationId)) return EquipmentResult.Fail("duplicate");
            FinishUpgrades(s, nowMs);
            var status = Status(s, owner, id, nowMs); if (!status.CanUpgrade) return EquipmentResult.Fail(status.Reason);
            UpgradeQuote(id, status.NextTier, out var quote); long clock = s.Equipment.LastClock;
            if (clock + quote.DurationMs > MaxClock) return EquipmentResult.Fail("unavailable");
            var entry = s.Equipment.Entry(owner, id);
            entry.PendingTier = status.NextTier; entry.StartedAt = clock; entry.ReadyAt = clock + quote.DurationMs;
            s.Credits -= quote.Price; s.Equipment.Spent += quote.Price;
            PatrolEngine.Commit(s, operationId);
            return new EquipmentResult { Ok = true, Tier = status.NextTier, Price = quote.Price, DurationMs = quote.DurationMs, ReadyAt = entry.ReadyAt };
        }

        // ---------- upgrade-gameplay.js ----------

        public static int RewardTotal(UpgradeRewards r) => (r.JokeTips + r.LuckyTips) * 10;

        /// <summary>Joke book and bobblehead bonus tips, rolled once per paid collection. Returns the bonus in tenths.</summary>
        internal static int AwardUpgradeTips(GameState s, bool alex, bool receptive, IRandom rng, out int jokeIndex)
        {
            var fx = Effects(s); var r = s.UpgradeRewards; int bonus = 0; jokeIndex = -1;
            if (!alex && receptive && Tier(s, Bootman, "jokes") > 0)
            {
                jokeIndex = r.JokeCursor++ % Jokes.Lines.Length;
                if (rng.Next01() < fx.JokeTipChance) { r.JokeTips++; bonus += 10; }
            }
            if (fx.LuckTipChance > 0 && rng.Next01() < fx.LuckTipChance) { r.LuckyTips++; bonus += 10; }
            s.Credits += bonus; return bonus;
        }

        /// <summary>One handbook roll per upset customer: on success the argument is skipped and they are ready to pay.</summary>
        public static bool TryCalmCustomer(GameState s, string id, IRandom rng)
        {
            var job = s.Job(id); double chance = Effects(s).CalmChance;
            if (job == null || chance <= 0 || job.Status != JobStatus.Booted || job.Wait > 0) return false;
            var c = job.Customer;
            if (!c.Present || !c.Upset || c.Greeted || c.CrashCase || job.Worker == Alex.Id || c.CalmChecked) return false;
            c.CalmChecked = true; s.Revision++;
            if (rng.Next01() >= chance) return false;
            c.Calmed = true; c.Greeted = true; if (c.LateQuipIndex >= 0) c.LateRemarkDone = true; s.UpgradeRewards.Calmed++;
            return true;
        }

        /// <summary>Null when the stored equipment is consistent with the rest of the save, otherwise the reason.</summary>
        internal static string Validate(GameState s)
        {
            var e = s.Equipment; if (e == null || e.Entries == null || e.Spent < 0 || e.LastClock < 0 || e.LastClock > MaxClock) return "equipment";
            int expected = 0; foreach (var owner in OwnerIds) foreach (var item in Items) if (Allowed(owner, item)) expected++;
            if (e.Entries.Count != expected) return "equipment entries";
            int maxTier = LevelCap(s);
            foreach (var owner in OwnerIds) foreach (var item in Items)
            {
                if (!Allowed(owner, item)) continue;
                var entry = e.Entry(owner, item.Id); bool baseItem = BaseInShop(owner, item.Id);
                if (entry == null || e.Entries.Count(x => x.Owner == owner && x.Id == item.Id) != 1) return "equipment entry";
                if (entry.Tier < (baseItem ? 1 : 0) || entry.Tier > maxTier) return "equipment tier";
                bool owned = baseItem ? s.Shop.Owned.Contains(item.Id) : entry.Tier > 0;
                if ((entry.Tier > 1 || entry.Pending) && !owned) return "equipment not owned";
                if (owner == Alex.Id && entry.Tier > 0 && !s.Rookie.Hired) return "equipment hire";
                if (entry.Pending)
                {
                    if (!UpgradeQuote(item.Id, entry.PendingTier, out var q) || entry.PendingTier != entry.Tier + 1 || entry.PendingTier > maxTier) return "equipment pending";
                    if (entry.StartedAt < 0 || entry.StartedAt > e.LastClock || entry.ReadyAt - entry.StartedAt != q.DurationMs) return "equipment clock";
                }
                else if (entry.PendingTier != 0) return "equipment pending";
            }
            if (Spending(e) != e.Spent) return "equipment ledger";
            var r = s.UpgradeRewards;
            if (r == null || r.JokeTips < 0 || r.LuckyTips < 0 || r.JokeCursor < 0 || r.Calmed < 0 || r.JokeTips > s.Paid || r.LuckyTips > s.Paid || r.JokeCursor > s.Paid || r.Calmed >= s.NextCustomer) return "upgrade rewards";
            return null;
        }
    }

    /// <summary>BOOTMAN_JOKES from upgrade-gameplay.js (told with the pocket joke book).</summary>
    public static class Jokes
    {
        public static readonly string[] Lines =
        {
            "I tried a desk job. It did not have enough parking spaces.",
            "These boots were made for staying exactly where you are.",
            "My cat applied for this job. Too many claws in the contract.",
            "Alex calls this a wheel surprise. We are working on his wording.",
            "I bought a motivational calendar. Every day says keep moving.",
            "The ducks offered to help with collections. Their bill was outrageous.",
            "I organized my trunk alphabetically. Boots, boots, more boots.",
            "My bobblehead agrees with every business decision. Finally, a supportive manager.",
            "I asked the squirrel for career advice. Apparently I should diversify my nuts.",
            "The secret to customer service? Listen first. Save the dad joke for later.",
        };
    }
}
