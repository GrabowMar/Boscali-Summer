using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// What the pilot can read aboard Clause Nine, page by page, by the name of the place (docs/design/clause-nine/tools/cn_rooms.py), and the
// skies the forecaster offers.
internal static class ClauseNineTexts
{
    internal static readonly Dictionary<string, (string Prompt, string[] Pages)> Reading = new Dictionary<string, (string, string[])>
    {
        ["sight"] = ("READ THE NOTE", new[]
        {
            "LANDING SIGHT\nOne truck mirror, one lamp.\nIf you can see the lamp in the mirror, you are fine.\nIf you can see yourself, go round.\nDEACON",
        }),
        ["bombs"] = ("READ THE SIGN", new[]
        {
            "THIS BOX IS LOCKED FOR A REASON\nAsking twice is not a second reason.\nGRAVEL has the key.",
        }),
        ["briefing"] = ("READ THE BOARD", new[]
        {
            "FLYING FROM HER\n161 m of deck. A Cricket stops in 149.\nTake off: full throttle, hold the middle of the strip, let the ramp do the rest.\n" +
            "Land: from astern, to the left of the house, wheels down early. The house does not move.",
            "THE CONTRACT, CLAUSE NINE\nThe client pays a bonus for every hostile vehicle or aircraft stopped.\nIt has bought a week of fuel, a handful of times.\n" +
            "By hand: this time it bought a ship.",
            "TODAY\nThree Crickets, all leased. Bring back three.",
        }),
        ["medic"] = ("READ THE CARD", new[]
        {
            "SICK BAY\nTwo beds, one medic, no insurance.\nIf you woke up in here you are fine. Go and tell GRAVEL what you did with the aircraft.",
        }),
        ["chess"] = ("LOOK AT THE GAME", new[]
        {
            "White owes Black four dollars and an apology.\nBlack to move, since Tuesday.\nDo not touch. That means you, PICKLE.",
        }),
        ["coffee"] = ("POUR A COFFEE", new[]
        {
            "It is hot.\nThat is all anybody aboard has ever said for it.",
        }),
        ["board"] = ("READ THE NOTICES", new[]
        {
            "CALDER LINES, SAFETY NOTICE 14\nNo smoking on the vehicle deck.\nBy hand: there is jet fuel on the vehicle deck now. STILL no smoking.",
            "COFFEE\nHalf a dollar a cup. It was never free, you were never told.\nLEDGER",
            "THE ROOF\nPeople ask why the radar is still on its trailer. Read the lease: clause 4, radar and trailer may not be parted. Now neither are we.\nSENTRY",
            "SEVEN O'CLOCK\nEverybody eats at seven. Pilots are everybody.\nGRAVEL",
        }),
        ["tower_log"] = ("READ THE LANDING LOG", new[]
        {
            "LANDINGS\n0610  DEACON  149 m\n0622  PICKLE  158 m, says the deck moved\n0631  SPEEDBUMP  went round twice, talked all the way\n0640  WIDOW  no remarks",
        }),
        ["chart"] = ("LOOK AT THE CHART", new[]
        {
            "Two hundred metres under her, sand.\nNearest land: too far to swim, near enough to worry about.\nThe pencil circle is LEDGER's. It is not a range ring, it is the fuel budget.",
        }),
        ["log"] = ("READ THE LOG BOOK", new[]
        {
            "DAY 61\nFloated 0412 on the top of the tide, 8 cm to spare. Mrs. Rao waved. She kept the receipt.",
            "DAY 63\nThe concrete holds and she rolls like a ship again. One engine, 15 knots, and a hole in the stern where the other one was.",
            "DAY 66\nFirst landing of a Cricket: 149 m of 161. Nobody said a word until the propeller stopped. Then everybody did.",
            "DAY 70\nAt anchor. LEDGER is in the master's chair again.",
        }),
    };

    // What the forecast board waits for: the words on it and the sky of SkyLibrary.
    internal static readonly (string Wish, string Sky)[] Forecast =
    {
        ("WAIT FOR FAIR WEATHER", "Fair-weather cumulus"),
        ("WAIT FOR BROKEN CLOUD", "Broken congestus line"),
        ("WAIT FOR RAIN", "Steady rain"),
        ("WAIT FOR A STORM", "Supercell day"),
        ("WAIT FOR SEA FOG", "Sea fog bank"),
    };
}
