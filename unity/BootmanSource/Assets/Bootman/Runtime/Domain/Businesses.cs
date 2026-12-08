namespace Bootman.Domain
{
    /// <summary>
    /// Original in-game business names. The web game's data used real brand names; Chris asked (2026-12-08) for
    /// names that avoid trademark conflicts. Red Door Tavern and Bar is the game's own business and stays.
    /// Area ids are unchanged so saves and source data still line up.
    /// </summary>
    public static class Businesses
    {
        public const string FrontLotCafe = "Neighborhood Cafe";       // was a real coffee chain
        public const string CourtyardPharmacy = "Corner Care Pharmacy"; // was a real pharmacy chain
        public const string RedDoor = "Red Door Tavern and Bar";      // unchanged
        public const string MarketGrocer = "Harvest Lane Market";     // was a real grocery chain
        public const string GasStation = "Sunrise Fuel";             // was a real fuel brand
        public const string DeliveryService = "FOOD DELIVERY";         // was a real delivery app

        public static string ForArea(string areaId)
        {
            switch (areaId)
            {
                case "front": return FrontLotCafe;
                case "courtyard": return CourtyardPharmacy;
                case "service": return RedDoor;
                case "market": return MarketGrocer;
                case "gas-station": return GasStation;
                case "baseball-parking": return "Town Ballpark";
                case "apartments-west": return "Meadow Court";
                case "apartments-east": return "Oak Terrace";
                default: return areaId;
            }
        }
    }
}
