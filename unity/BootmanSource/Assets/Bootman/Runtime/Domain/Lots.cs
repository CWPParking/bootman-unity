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
    /// (zonePatterns and the initial-case formula). Two sets of coordinates exist for them: the web game's plain grid,
    /// which the default LotGeometry routes are built for, and the art thread's lot plans (centred island, ring aisle,
    /// building at +Z, entrance bottom centre; LotPlan.cs must match within 1 cm). UseArtPlan picks one. It must be
    /// switched on in the same merge that brings in the art thread's PlanLotGeometry, or routes will not fit the bays.
    /// Not included: the web game's curb spaces, the limo and the Level 3 expansion lots.
    /// </summary>
    public static class Lots
    {
        public const float GridX = 6.8f, GridZ = 6.1f;
        public static readonly bool UseArtPlan = false;
        /// <summary>The art plan's x, z, heading for a bay (1-based), whichever set is in use.</summary>
        public static float[] Plan(string area, int bay) => Layout[area][bay - 1];
        public static bool PlanFireLane(string slotId) => FireLaneBays.Contains(slotId);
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
        // bay -> x, z, heading. Positions drawn kerbside in the fire lane are marked in FireLaneBays.
        static readonly Dictionary<string, float[][]> Layout = new Dictionary<string, float[][]>
        {
            { "courtyard", new[] { new[] { -3.5f, -5, 90 }, new[] { -3.5f, 4, 90 }, new[] { -3.5f, 7, 90 }, new[] { 3.5f, -2, 270 }, new[] { -3.5f, 1, 90 }, new[] { 3.5f, 1, 270 }, new[] { 3.5f, 4, 270 }, new[] { 3.5f, 7, 270 }, new[] { -3.5f, -2, 90 }, new[] { 3.5f, -5, 270 } } },
            { "service", new[] { new[] { -1.45f, 16.8f, 0 }, new[] { 7.25f, 16.8f, 0 }, new[] { -2.75f, 5.5f, 90 }, new[] { 10.15f, 16.8f, 0 }, new[] { -10.15f, 16.8f, 0 }, new[] { 2.75f, 5.5f, 270 }, new[] { 1.45f, 16.8f, 0 }, new[] { -2.75f, 2.5f, 90 }, new[] { 2.75f, 2.5f, 270 }, new[] { 12.3f, -2, 0 },
                new[] { -2.75f, -.5f, 90 }, new[] { -7.25f, 16.8f, 0 }, new[] { 2.75f, -.5f, 270 }, new[] { 4.35f, 16.8f, 0 }, new[] { -2.75f, -3.5f, 90 }, new[] { 2.75f, -3.5f, 270 }, new[] { -2.75f, -6.5f, 90 }, new[] { 2.75f, -6.5f, 270 }, new[] { -4.35f, 16.8f, 0 }, new[] { -2.75f, -9.5f, 90 } } },
            { "market", new[] { new[] { -2.75f, 3, 90 }, new[] { 5, 12.75f, 270 }, new[] { -2.75f, 0, 90 }, new[] { 2.75f, 3, 270 }, new[] { 2.75f, 0, 270 }, new[] { -2.75f, -3, 90 }, new[] { 2.75f, -3, 270 }, new[] { -10.8f, 2, 180 } } },
        };
        static readonly HashSet<string> FireLaneBays = new HashSet<string> { "service-10", "market-08" };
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
                    string slotId = $"{area.Id}-{i + 1:00}";
                    var at = UseArtPlan ? Layout[area.Id][i] : new[] { (i % cols - (cols - 1) / 2f) * GridX, .8f + (i / cols) * GridZ, 0f };
                    All.Add(new SlotDef(slotId, i + 1, zone, at[0], at[1], at[2], UseArtPlan && FireLaneBays.Contains(slotId), new Vehicle { Serial = 0, CaseId = caseId, ColorIndex = color, Type = type }, area.Id));
                    running++;
                }
                // The courtyard has a separate fire-lane opening that starts empty.
                if (area.Id == "courtyard") { All.Add(new SlotDef("courtyard-firelane", 0, "fire", UseArtPlan ? -12.2f : -(cols * GridX) / 2f - 2f, UseArtPlan ? 3f : -3.55f, UseArtPlan ? 180f : 0f, true, new Vehicle { Serial = 0, CaseId = "fire", ColorIndex = 0, Type = "sedan" }, area.Id, startsVacant: true)); running++; }
            }
            // Brian's limousine lies across Rear lot bays 17-19 (Secret.cs). It has its own position so it can be booted,
            // and stays empty until the secret is found. Bays 17-19 are not side by side in the current Rear lot plan, so
            // this position (between bays 17 and 18, across the island) is PROVISIONAL until the art plan gives the limo a place.
            var bays = Secret.LimoBays.Select(id => All.First(sl => sl.Id == id)).ToList();
            All.Add(new SlotDef(Secret.LimoId, 17, "double", UseArtPlan ? 0f : bays.Average(b => b.X), UseArtPlan ? -6.5f : bays.Average(b => b.Z), 90f, false,
                new Vehicle { Serial = 0, CaseId = "double", ColorIndex = VehicleLooks.Black, Type = "limo" }, Secret.Area, startsVacant: true) { Special = true });
            foreach (var s in All) { ById[s.Id] = s; if (!ByArea.TryGetValue(s.Area, out var list)) ByArea[s.Area] = list = new List<SlotDef>(); if (!s.Special) list.Add(s); }
        }

        public static SlotDef Get(string id) => id != null && ById.TryGetValue(id, out var s) ? s : null;
        /// <summary>The marked positions of a lot. The limo's own position is not one of them: use Get(Secret.LimoId).</summary>
        public static IReadOnlyList<SlotDef> In(string area) => area != null && ByArea.TryGetValue(area, out var list) ? list : (IReadOnlyList<SlotDef>)Array.Empty<SlotDef>();
        public static string AreaOf(string slotId) => Get(slotId)?.Area;
        public static bool Playable(string area) => ByArea.ContainsKey(area ?? "");
    }
}
