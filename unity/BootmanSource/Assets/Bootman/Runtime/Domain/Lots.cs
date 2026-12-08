using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Per-lot travel bookkeeping (visits and the "came back to an empty lot" guarantee from traffic.js).</summary>
    [Serializable]
    public class AreaVisit { public string Area; public int Visits; public int EmptyReturns; public bool DepartedEmpty; public float Wait; }

    public struct VisitResult { public bool Changed; public string Reason; public List<string> Arrivals; }

    /// <summary>
    /// Every parking position in town. The front lot keeps its approved Unity geometry (FrontLot). The Courtyard, Rear and
    /// Market lots are ported from release 83 as rules data: bay count, zones and starting cars follow engine.js
    /// (zonePatterns and the initial-case formula). Their coordinates are the web game's plain grid and are PROVISIONAL:
    /// no approved Unity layout exists for them yet, so presentation must not treat them as final.
    /// Not included: the web game's curb spaces, the limo and the Level 3 expansion lots.
    /// </summary>
    public static class Lots
    {
        public const float GridX = 6.8f, GridZ = 6.1f;
        public static readonly List<SlotDef> All = new List<SlotDef>();
        static readonly Dictionary<string, SlotDef> ById = new Dictionary<string, SlotDef>();
        static readonly Dictionary<string, List<SlotDef>> ByArea = new Dictionary<string, List<SlotDef>>();

        static readonly Dictionary<string, string[]> ZonePatterns = new Dictionary<string, string[]>
        {
            { "courtyard", new[] { "double", "reserved", "accessible", "delivery30", "paid", "paid", "reserved", "accessible", "paid", "double" } },
            { "service", new[] { "accessible", "delivery", "paid", "delivery30", "reserved", "paid", "accessible", "double", "paid", "fire", "paid", "reserved", "paid", "accessible", "paid", "paid", "double", "paid", "reserved", "paid" } },
            { "market", new[] { "accessible", "delivery30", "paid", "reserved", "paid", "paid", "double", "fire" } },
        };
        // The nine original cars of the web game keep their cases and looks (legacy table in engine.js).
        static readonly Dictionary<string, (string caseId, int color, string type)[]> Originals = new Dictionary<string, (string, int, string)[]>
        {
            { "courtyard", new[] { ("double", 3, "suv"), ("reservedMissing", 4, "coupe"), ("accessValid", 5, "hatch") } },
            { "service", new[] { ("accessExpired", 6, "suv"), ("delivery", 7, "pickup"), ("unknown", 8, "sedan") } },
        };
        static readonly Dictionary<string, int> Columns = new Dictionary<string, int> { { "courtyard", 3 }, { "service", 4 }, { "market", 2 } };

        static Lots()
        {
            foreach (var s in FrontLot.Slots) All.Add(s);
            int running = All.Count;
            foreach (var area in Areas.Core)
            {
                if (area.Id == FrontLot.AreaId) continue;
                var zones = ZonePatterns[area.Id]; int cols = Columns[area.Id];
                for (int i = 0; i < area.Capacity; i++)
                {
                    string zone = zones[i]; var choices = Cases.ZoneCases[zone];
                    var original = Originals.TryGetValue(area.Id, out var o) && i < o.Length ? o[i] : ((string)null, -1, (string)null);
                    string caseId = original.Item1 ?? (zone == "delivery30" ? "deliveryOverstay" : area.Id == "courtyard" && i == 4 ? "fire"
                        : zone == "paid" ? (i % 4 == 0 ? "paid" : i % 5 == 0 ? "grace" : "unpaid") : choices[i % Math.Min(2, choices.Length)]);
                    int color = original.Item2 >= 0 ? original.Item2 : running * 3 % 11; // the web palette has 11 colours; black only arrives later
                    string type = original.Item3 ?? VehicleLooks.BodyTypes[i % VehicleLooks.BodyTypes.Length];
                    float x = (i % cols - (cols - 1) / 2f) * GridX, z = .8f + (i / cols) * GridZ;
                    All.Add(new SlotDef($"{area.Id}-{i + 1:00}", i + 1, zone, x, z, 0f, false, new Vehicle { Serial = 0, CaseId = caseId, ColorIndex = color, Type = type }, area.Id));
                    running++;
                }
                // The courtyard has a separate fire-lane opening that starts empty.
                if (area.Id == "courtyard") { All.Add(new SlotDef("courtyard-firelane", 0, "fire", -(cols * GridX) / 2f - 2f, -3.55f, 0f, true, new Vehicle { Serial = 0, CaseId = "fire", ColorIndex = 0, Type = "sedan" }, area.Id, startsVacant: true)); running++; }
            }
            // Brian's limousine lies across Rear lot bays 17-19 (Secret.cs). It has its own position so it can be booted,
            // and stays empty until the secret is found.
            var bays = Secret.LimoBays.Select(id => All.First(sl => sl.Id == id)).ToList();
            All.Add(new SlotDef(Secret.LimoId, 17, "double", bays.Average(b => b.X), bays.Average(b => b.Z), 90f, false,
                new Vehicle { Serial = 0, CaseId = "double", ColorIndex = VehicleLooks.Black, Type = "limo" }, Secret.Area, startsVacant: true) { Special = true });
            foreach (var s in All) { ById[s.Id] = s; if (!ByArea.TryGetValue(s.Area, out var list)) ByArea[s.Area] = list = new List<SlotDef>(); list.Add(s); }
        }

        public static SlotDef Get(string id) => id != null && ById.TryGetValue(id, out var s) ? s : null;
        public static IReadOnlyList<SlotDef> In(string area) => area != null && ByArea.TryGetValue(area, out var list) ? list : (IReadOnlyList<SlotDef>)Array.Empty<SlotDef>();
        public static string AreaOf(string slotId) => Get(slotId)?.Area;
        public static bool Playable(string area) => ByArea.ContainsKey(area ?? "");
    }
}
