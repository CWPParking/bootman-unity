using System;
using Bootman.Domain;

namespace Bootman.Game.Ui
{
    /// <summary>Wording for the menu screens. Engine-free so it can be checked outside Unity.</summary>
    public static class MenuText
    {
        public static string Credits(int tenths) => Rules.FormatCredits(tenths) + " cr";

        /// <summary>"45 s", "3 min 20 s", "2 h 05 min", "1 d 4 h".</summary>
        public static string Duration(long ms)
        {
            long s = Math.Max(0, (ms + 999) / 1000);
            if (s < 60) return s + " s";
            if (s < 3600) return s / 60 + " min" + (s % 60 > 0 ? " " + s % 60 + " s" : "");
            if (s < 86400) return s / 3600 + " h " + (s % 3600 / 60).ToString("00") + " min";
            return s / 86400 + " d " + s % 86400 / 3600 + " h";
        }

        /// <summary>Why a shop purchase was refused (ShopResult.Reason), in the player's words.</summary>
        public static string ShopReason(string reason, ShopItem item, long waitMs = 0)
        {
            switch (reason)
            {
                case "credits": return "Not enough credits yet.";
                case "owned": return "You already own this.";
                case "level": return "Unlocks at Level " + (item?.MinLevel ?? 2) + ".";
                case "collections": return "Unlocks after " + (item?.MinCollections ?? 0) + " paid collections.";
                case "prerequisite": return "Open the " + (item?.Requires == "courtyard" ? "Courtyard" : "Rear") + " lot first.";
                case "lot": return "Unlock this lot first.";
                case "daily-limit": return waitMs > 0 ? "Two a day is the limit. Next one in " + Duration(waitMs) + "." : "Two a day is the limit.";
                case "duplicate": return "That purchase already went through.";
                default: return "Not available right now.";
            }
        }

        /// <summary>Why a piece of equipment cannot be upgraded right now (EquipmentStatus.Reason).</summary>
        public static string GearReason(EquipmentStatus st)
        {
            switch (st.Reason)
            {
                case "hire": return "Hire Alex first.";
                case "upgrading": return "Upgrading. Ready in " + Duration(st.RemainingMs) + ".";
                case "not-owned": return "Buy it to start upgrading.";
                case "level": return "Top tier for Level " + st.MaxTier + ". Level up to go further.";
                case "credits": return "Needs " + Credits(st.UpgradePrice) + ".";
                default: return "";
            }
        }

        /// <summary>Alex's coaching card (RookieState.Coaching).</summary>
        public static string Coaching(string code)
        {
            switch (code)
            {
                case "declined": return "You told Alex to leave it. That car was a real violation, so that was a missed boot.";
                case "correct-no": return "Good call. That car was parked legally and Alex left it alone.";
                case "unverified": return "The evidence could not be verified, so no boot. Alex is learning to check first.";
                case "wrong-yes": return "You said yes, but that car was not a bootable violation. Alex did not boot it.";
                case "stale": return "The car had already gone by the time you answered.";
                case "handoff": return "Boot Girl went after Alex's customer, so this collection is yours now. The boots are still his.";
                default: return "";
            }
        }

        public static string AlexResult(AlexResult r)
        {
            if (r == null || !r.Present) return "";
            string kind = r.Kind == AlexKind.Free ? "Free removal" : r.Kind == AlexKind.Discount ? "Discounted collection" : "Full collection";
            return kind + ": received " + Credits(r.Received) + ", Alex's commission " + Credits(r.Commission) + ", you keep " + Credits(r.Net) + ".";
        }

        public static string CommunityStage(CommunityRequest r)
        {
            if (r == null) return "Nobody is asking right now.";
            switch (r.Stage)
            {
                case "pending": return "A neighbour is waiting to talk to you.";
                case "approach": return "A neighbour is walking over.";
                case "asking": return "A neighbour is asking for a " + Credits(Community.Donation) + " donation to help the community.";
                case "blessing": return "Thank you. A helper will look out for your boots.";
                default: return "The neighbour is heading off.";
            }
        }
    }
}
