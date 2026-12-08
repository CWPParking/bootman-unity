using System.Collections.Generic;

namespace Bootman.Domain
{
    public enum Tone { Good, Bad, Neutral, Unknown }

    public sealed class EvidenceCheck
    {
        public readonly string Label; public readonly string Value; public readonly Tone Tone;
        public EvidenceCheck(string label, string value, Tone tone) { Label = label; Value = value; Tone = tone; }
    }

    /// <summary>Inspection evidence profile, ported verbatim from PROFILES in reference-web/dist/engine.js (release 83).</summary>
    public sealed class CaseProfile
    {
        public readonly string Id; public readonly string Reason; public readonly bool Eligible;
        public readonly EvidenceCheck[] Checks; public readonly string Note;
        public CaseProfile(string id, string reason, bool eligible, EvidenceCheck[] checks, string note)
        { Id = id; Reason = reason; Eligible = eligible; Checks = checks; Note = note; }
    }

    public static class Cases
    {
        static EvidenceCheck C(string l, string v, string t) =>
            new EvidenceCheck(l, v, t == "bad" ? Tone.Bad : t == "good" ? Tone.Good : t == "unknown" ? Tone.Unknown : Tone.Neutral);

        static CaseProfile P(string id, string reason, bool eligible, string note, params EvidenceCheck[] checks) =>
            new CaseProfile(id, reason, eligible, checks, note);

        public static readonly Dictionary<string, CaseProfile> Profiles = new Dictionary<string, CaseProfile>();

        static Cases()
        {
            void Add(CaseProfile p) => Profiles[p.Id] = p;
            Add(P("noParking", "No Parking", true, "This vehicle is parked alongside a red outer curb marked NO CURB PARKING.",
                C("Parking position", "PARKED ALONG THE OUTER CURB", "bad"), C("Curb marking", "RED CURB · NO CURB PARKING", "bad"), C("Parking area", "Outside a marked parking bay", "bad")));
            Add(P("fire", "Fire lane", true, "This vehicle is inside the marked fire lane.",
                C("Parking position", "INSIDE THE FIRE LANE", "bad"), C("Posted sign", "NO PARKING · FIRE LANE", "bad"), C("Vehicle check", "Unattended vehicle", "neutral")));
            Add(P("unpaid", "Unpaid parking", true, "No payment was found, and the grace period has ended.",
                C("Payment lookup", "PAYMENT NOT FOUND", "bad"), C("Grace period", "GRACE PERIOD ENDED", "bad"), C("Posted sign", "Paid parking required", "neutral")));
            Add(P("paid", "Parking authorized", false, "The driver paid and is parked correctly. Leave this vehicle.",
                C("Payment lookup", "VALID PAYMENT FOUND", "good"), C("Parking position", "Inside a marked space", "good"), C("Parking session", "42 minutes remaining", "good")));
            Add(P("grace", "Grace period active", false, "The grace period has not ended. Leave this vehicle.",
                C("Payment lookup", "Payment not found yet", "neutral"), C("Grace period", "GRACE PERIOD STILL ACTIVE", "good"), C("Decision", "Not eligible for enforcement", "good")));
            Add(P("unknown", "Unable to verify", false, "An unavailable record is not evidence of a violation. Leave this car.",
                C("Payment lookup", "UNABLE TO VERIFY", "unknown"), C("Connection", "Payment records unavailable", "unknown"), C("Decision", "Do not boot without verified evidence", "neutral")));
            Add(P("double", "Double parking", true, "The vehicle crosses the line and takes part of a second space.",
                C("Parking position", "OCCUPIES TWO SPACES", "bad"), C("Bay markings", "Vehicle crosses the dividing line", "bad"), C("Posted sign", "One vehicle per marked space", "neutral")));
            Add(P("reservedMissing", "Reserved space", true, "This reserved space requires a manager permit. None was found.",
                C("Space assignment", "RESERVED · CAFE MANAGER", "bad"), C("Permit lookup", "REQUIRED PERMIT NOT FOUND", "bad"), C("Verification", "Permit records checked successfully", "neutral")));
            Add(P("reservedValid", "Parking authorized", false, "This vehicle has the required permit for the reserved space.",
                C("Space assignment", "RESERVED · CAFE MANAGER", "neutral"), C("Permit lookup", "VALID MANAGER PERMIT", "good"), C("Parking position", "Inside the assigned space", "good")));
            Add(P("accessExpired", "Expired accessible permit", true, "The displayed permit expired in 2022. No current permit was found.",
                C("Permit inspection", "EXPIRED IN 2022", "bad"), C("Replacement permit", "NO CURRENT PERMIT FOUND", "bad"), C("Posted sign", "Valid accessible permit required", "neutral")));
            Add(P("accessMissing", "No accessible permit", true, "This accessible bay requires a valid permit. None was found.",
                C("Permit inspection", "NO VALID PERMIT DISPLAYED", "bad"), C("Permit lookup", "NO CURRENT PERMIT FOUND", "bad"), C("Posted sign", "Valid accessible permit required", "neutral")));
            Add(P("accessValid", "Parking authorized", false, "A valid, current accessible permit is displayed. Leave this vehicle.",
                C("Permit check", "VALID ACCESSIBLE PERMIT", "good"), C("Expiry check", "Permit is current", "good"), C("Parking position", "Inside the designated bay", "good")));
            Add(P("delivery", "Blocked delivery entrance", true, "The vehicle blocks the marked delivery access area.",
                C("Parking position", "DELIVERY ACCESS OBSTRUCTED", "bad"), C("Ground markings", "KEEP CLEAR · NO PARKING", "bad"), C("Vehicle check", "Unattended vehicle", "neutral")));
            Add(P("deliveryOverstay", "Delivery parking over 30 minutes", true, "This delivery vehicle has exceeded the posted 30-minute limit and its grace period.",
                C("Posted limit", "30 MIN FOOD DELIVERY", "neutral"), C("Parking duration", "52 minutes - limit exceeded", "bad"), C("Grace period", "15 min grace period ended", "bad")));
            Add(P("deliveryValid", "Parking authorized", false, "This driver is picking up food and is within the 30-minute limit. Leave this vehicle.",
                C("Space assignment", "30 MIN FOOD DELIVERY", "neutral"), C("Delivery check", "ACTIVE FOOD PICKUP", "good"), C("Parking duration", "12 MINUTES · WITHIN LIMIT", "good")));
        }

        /// <summary>zoneCases from engine.js. Refill draws from these (delivery30 refills use its own list, see PatrolEngine).</summary>
        public static readonly Dictionary<string, string[]> ZoneCases = new Dictionary<string, string[]>
        {
            { "curb", new[] { "noParking" } },
            { "paid", new[] { "unpaid", "unpaid", "paid", "grace", "unknown", "fire" } },
            { "double", new[] { "double", "double", "paid" } },
            { "reserved", new[] { "reservedMissing", "reservedMissing", "reservedValid" } },
            { "accessible", new[] { "accessExpired", "accessMissing", "accessValid" } },
            { "fire", new[] { "fire" } },
            { "delivery", new[] { "delivery" } },
            { "delivery30", new[] { "deliveryOverstay", "deliveryOverstay", "deliveryValid", "unpaid", "paid", "grace", "unknown" } },
        };

        public static readonly string[] Delivery30Refill = { "deliveryOverstay", "deliveryOverstay", "deliveryValid" };

        public static CaseProfile Get(string id) => Profiles.TryGetValue(id ?? "", out var p) ? p : null;
    }

    public static class VehicleLooks
    {
        // colors and bodyTypes from engine.js, plus clean black (0x07080a) that Chris asked for; appended so saved colour indexes keep their meaning
        public static readonly string[] ColorNames = { "Blue", "Red", "Cream", "Olive", "Silver", "Orange", "White", "Red", "Teal", "Navy", "Copper", "Black" };
        public static readonly int[] ColorHex = { 0x356b9c, 0xb74c43, 0xd9d4b9, 0x71816a, 0xa9b8c2, 0xc88642, 0xebe7db, 0xa64b40, 0x488785, 0x314d69, 0xb98763, 0x07080a };
        public const int Black = 11; // index of clean black in ColorHex
        public static readonly string[] BodyTypes = { "sedan", "hatch", "suv", "coupe", "pickup" };
        public static string BodyName(string type) =>
            type == "hatch" ? "hatchback" : type == "suv" ? "SUV" : type ?? "car";
        public static string Describe(Vehicle v) => ColorNames[v.ColorIndex % ColorNames.Length] + " " + BodyName(v.Type);
    }
}
