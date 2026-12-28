using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// What the pilot can read aboard Clause Nine, page by page, by the name of the place (docs/design/clause-nine/tools/cn_*.py), what
// comes of small things one can do there, and the skies the forecaster offers.
internal static class ClauseNineTexts
{
    internal static readonly Dictionary<string, (string Prompt, string[] Pages)> Reading = new Dictionary<string, (string, string[])>
    {
        // ---- the flight deck and the main deck
        ["sight"] = ("READ THE NOTE", new[]
        {
            "LANDING SIGHT\nOne truck mirror, one lamp.\nIf you can see the lamp in the mirror, you are fine.\nIf you can see yourself, go round.\nDEACON",
        }),
        ["bombs"] = ("READ THE SIGN", new[]
        {
            "THIS BOX IS LOCKED FOR A REASON\nAsking twice is not a second reason.\nGRAVEL has the key.",
        }),
        ["splice"] = ("PRACTISE THE SPLICE", new[]
        {
            "1 OF 4\nUnlay the strands. Fewer than that.",
            "2 OF 4\nTuck against the lay. Against.",
            "3 OF 4\nIt looks like a bird's nest now. That is normal. Carry on.",
            "4 OF 4\nAn eye splice, of a kind. It would hold a small dog, or a proud one for a while.",
        }),

        // ---- the house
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
        ["board"] = ("READ THE NOTICES", new[]
        {
            "CALDER LINES, SAFETY NOTICE 14\nNo smoking on the vehicle deck.\nBy hand: there is jet fuel on the vehicle deck now. STILL no smoking.",
            "COFFEE\nHalf a dollar a cup. It was never free, you were never told.\nLEDGER",
            "THE ROOF\nPeople ask why the radar is still on its trailer. Read the lease: clause 4, radar and trailer may not be parted. Now neither are we.\nSENTRY",
            "BELOW\nEverything under the garage is open again and swept. If you find a hard hat, it was here before you. If you find a cat, that is BALLAST. He is on the payroll.",
            "SEVEN O'CLOCK\nEverybody eats at seven. Pilots are everybody.\nGRAVEL",
        }),
        ["menu"] = ("READ THE MENU", new[]
        {
            "THIS WEEK\nMON rice and beans, TUE beans and rice\nWED curry, THU curry again\nFRI what PICKLE caught\nSAT nothing, see FRI\nSUN pancakes",
            "THE RULE\nSeven sharp. Who comes at five past washes up.\nWho asks what is in it cooks tomorrow.\nG.",
        }),
        ["cold_room"] = ("LOOK INTO THE COLD ROOM", new[]
        {
            "COLD ROOM, 3 DEGREES\nNineteen cabbages, half a cow, eggs for a week, and a box marked NOT FOOD.\nNobody has opened the box marked NOT FOOD.",
        }),
        ["books"] = ("TAKE A BOOK", new[]
        {
            "KNOTS FOR PEOPLE WHO SHOULD KNOW BETTER\nChapter one. Put the rope down.",
            "THE SEA IS NOT YOUR FRIEND, third edition\nThe first edition was politer about it.",
            "GULLS AND TERNS OF THE BOSCALI COAST\nIn pencil beside the herring gull: engine 2, a Thursday.",
            "TEN MOVES TO WIN AT CHESS\nThe last page is torn out. WIDOW knows by whom.",
            "A NOTEBOOK\nPage one says 'After this contract'.\nPage two is full. So is page three. It is a list of places with trees.",
        }),
        ["tower_log"] = ("READ THE LANDING LOG", new[]
        {
            "LANDINGS\n0610  DEACON  149 m\n0622  PICKLE  158 m, says the deck moved\n0631  SPEEDBUMP  went round twice, talked all the way\n0640  WIDOW  no remarks",
            "ALSO SEEN\n0702  one gull, 0 m, very good\n0705  the same gull, on the radar dish\n0706  SENTRY, on the roof, with a broom",
        }),
        ["ledger"] = ("READ THE BOOK", new[]
        {
            "THE BOOK\nFuel, a week of it: paid by clause nine\nOne ship: also clause nine, this time\nOwed to Mrs. Rao: 700 000. She sends a postcard every month. It is always the same beach.",
            "THE BOOK\nCoffee, 61.50\nOf that PICKLE, 40.50\nTins for the cat, 12.00, under 'machinery, spares'",
            "A SLIP BETWEEN THE PAGES\nNot the combination. Do not write the combination in here again.\n9 left, 41 right, 1 left.\nL.",
        }),
        ["ship_model"] = ("LOOK AT THE MODEL", new[]
        {
            "CALDER PRUDENCE, 1 TO 200\nKumsan's yard at Dalsan, 2036. Two engines, two cranes, two rotor sails, and no flight deck.\nSomebody has glued a paper Cricket to the hatch covers.",
        }),
        ["chart"] = ("LOOK AT THE CHART", new[]
        {
            "Forty-one metres under her, sand, and one lorry nobody has claimed.\nShe lies to five shackles. Swinging room is good, holding ground is better.",
            "FIVE KILOMETRES WEST\nRao's beach. Close enough to see what becomes of ships that stop paying.\nIn pencil: she waves.",
            "The pencil circle is LEDGER's. It is not a range ring.\nIt is the fuel budget.",
        }),
        ["log"] = ("READ THE LOG BOOK", new[]
        {
            "DAY 61\nFloated 0412 on the top of the tide, 8 cm to spare. Mrs. Rao waved. She kept the receipt.",
            "DAY 63\nThe concrete holds and she rolls like a ship again. One engine, 15 knots, and a hole in the stern where the other one was.",
            "DAY 66\nFirst landing of a Cricket: 149 m of 161. Nobody said a word until the propeller stopped. Then everybody did.",
            "DAY 70\nAt anchor. LEDGER is in the master's chair again.",
            "DAY 74\nLit every lamp below for the first time. Counted the crew twice. We are one more than we were, and it purrs.",
        }),

        // ---- below
        ["spanners"] = ("LOOK AT THE SPANNERS", new[]
        {
            "THE SPANNER WALL\nEvery spanner has its shape painted behind it, so that one can see what is missing.\nThe 46 is missing. It is always the 46.",
            "BY HAND, BELOW\nWhoever has the 46: I do not want to know why. I want the 46.\nA. RAO",
        }),
        ["er_log"] = ("READ THE ENGINE LOG", new[]
        {
            "ENGINE ROOM, HOUR 41 211\nMain engine 1: runs. Main engine 2: sold over our own ramp. Its bed is a gym now. The gym makes more noise.",
            "DAY 64\nThe third cylinder runs hot, as it did for the last owner and the one before. It is not a fault. It is a character.",
            "DAY 68\nTurning gear IN to look at a bearing. Turning gear OUT again before starting. I write it down because of the last ship I served in.",
            "DAY 71\nMy mother cut up 140 ships and sent this one back. I came along to see that nobody wastes it.\nA. RAO, chief engineer",
        }),
        ["steer_card"] = ("READ THE CARD", new[]
        {
            "STEERING HER FROM HERE\n1  One pump on. Two if somebody shouts.\n2  Somebody on the phone to the bridge.\n3  Turn the small wheel and wait. She answers when she has thought about it.\n4  Do not argue with the bridge. They have windows.",
        }),
        ["engine_hung"] = ("READ THE TAG", new[]
        {
            "TAG ON THE ENGINE\nCricket, tail number 2. Swallowed one gull.\nGull: total loss.\nEngine: waits for a blade from a man who knows a man.",
        }),
        ["bench_radio"] = ("LOOK AT THE BENCH", new[]
        {
            "ON THE BENCH\nOne radio, older than whoever repairs it. It works as long as you hold the blue wire.\nDo NOT hold the blue wire.\nSENTRY",
        }),
        ["microscope"] = ("LOOK DOWN THE MICROSCOPE", new[]
        {
            "UNDER THE LENS\nThe edge of a turbine blade, and in it a crack no wider than a hair.\nThat is why it lies here and not in an engine.",
        }),
        ["stores_book"] = ("READ THE STORES BOOK", new[]
        {
            "WHO TOOK WHAT\n2 lamps, warm white: TIFA TOWER\n1 rope, 30 m: SPEEDBUMP\n1 rope, 30 m, again: SPEEDBUMP\n1 spanner, 46: cannot be read",
            "BY HAND\nIf you take the last one of anything, say so.\nIf you took the last one of everything, say so quickly.\nLEDGER",
        }),
    };

    // What is in LEDGER's safe, once it stands open.
    internal static readonly string[] InTheSafe =
    {
        "IN THE SAFE\nForty-one passports. One bottle, two glasses. A lease in triplicate.\nLess money than one would hope.",
        "UNDERNEATH\nA photograph of a receipt: Rao & Daughters, plot 61, one ship, used. No returns.\nOn the back, in LEDGER's hand: we will see.",
    };

    // One line of these at every press, never the same twice running; the sound that goes with it.
    internal static readonly Dictionary<string, (string Prompt, string Clip, string[] Lines)> Doings = new Dictionary<string, (string, string, string[])>
    {
        ["coffee"] = ("POUR A COFFEE", "clause-pour", new[]
        {
            "It is hot.\nThat is all anybody aboard has ever said for it.",
            "Half a dollar.\nLEDGER heard the machine from two decks up.",
            "Black, strong, and older than this shift.\nSomebody has written HOPE on the cup.",
        }),
        ["garden"] = ("WATER THE GARDEN", "clause-pour", new[]
        {
            "THE GARDEN\nBasil, chillies, one heroic lettuce. The propellers missed them again today.",
            "THE GARDEN\nWatered. Something has been at the lettuce. It was BALLAST. It is always BALLAST.",
            "THE GARDEN\nThe chillies are ready. The crew is not.",
        }),
        ["basin"] = ("WASH YOUR HANDS", "clause-water", new[]
        {
            "The water is warm and the duck is watching.\nNobody has ever signed for the duck.",
            "Hydraulic oil comes off with sugar and soap.\nThe sugar is LEDGER's. Be quick.",
        }),
        ["laundry"] = ("FEEL THE LAUNDRY", "clause-cloth", new[]
        {
            "The overalls are dry, the sheet is nearly dry.\nThe red sock belongs to nobody, and nobody wants to talk about it.",
            "Warm from the boiler.\nFor a moment it smells like somebody's home.",
        }),
        ["fridge"] = ("LOOK IN THE FRIDGE", "clause-fridge", new[]
        {
            "THE FRIDGE\nA pot marked GRAVEL'S and a pot marked NOT GRAVEL'S.\nIt is the same pot, seen from both sides.",
            "THE FRIDGE\nSix eggs, five of them named. Half a lemon. A roll of film.",
            "THE FRIDGE\nCheese. It has been here since Dalsan. It has seen more of the sea than SPEEDBUMP.",
        }),
        ["gun_cage"] = ("TRY THE KEYPAD", "clause-beep", new[]
        {
            "THE KEYPAD\nWrong. It was not 1234 either.",
            "THE KEYPAD\nWrong. Two decks up GRAVEL stops chewing.",
            "THE KEYPAD\nWrong. It now says GO AWAY, which nobody taught it.",
        }),
        ["bar"] = ("TAKE A COLD ONE", "clause-pour", new[]
        {
            "THE COUNTER\nCold, brown, and on the slate.\nThe slate is LEDGER's.",
            "THE COUNTER\nThe sign says OPEN. It has said OPEN since Lohapatnam. There is no switch.",
            "THE COUNTER\nHalf a glass. You fly tomorrow, and GRAVEL counts glasses.",
        }),
    };

    // BALLAST, stroked and fed.
    internal static readonly string[] Cat =
    {
        "BALLAST\nHe allows it.",
        "BALLAST\nHe smells of warm oil and of somebody else's dinner.",
        "BALLAST\nOne ear has a notch in it. The dogs on Rao's beach still talk about that day.",
        "BALLAST\nSix kilos. LEDGER has him in the book as trim.",
        "BALLAST\nYou may stop now. He will say when you may start again.",
    };
    internal const string Fed = "BALLAST\nGone in four bites. He looks at your pockets, then at you.";

    // What SENTRY's receiver finds between the noise. # is a figure, another one each time.
    internal static readonly string[] Stations =
    {
        "7 042.5 KHZ\nA woman, very calm:\n##### ##### #####\n##### ##### #####\nShe says it all twice. Then she starts again.",
        "6 215 KHZ\nA master somewhere south of here asks a master somewhere north of here whether his rain has stopped too.",
        "9 730 KHZ\nFootball. Somebody has scored, somebody disagrees, and forty thousand people are singing about it.",
        "4 996 KHZ\nA clock. One beep every second, and nobody has ever said whose clock.",
        "11 905 KHZ\nA dance band, two of them, one on top of the other. It is better than either.",
        "8 992 KHZ\nBoscali weather for ships at anchor:\nsea slight, visibility good, prospects # out of 10.",
    };

    internal const string Washed = "THE WASHER\nClean, and one sock short.\nIt is not the red one. The red one has never been washed.";
    internal const string Hot = "THE SHOWER\nHot. Somebody has left the good soap, and will regret it.", Cold = "THE SHOWER\nCold. The boiler is off, or PICKLE was here first.";
    internal const string Unlocked = "THE SAFE\n9 left, 41 right, 1 left. It opens as if it had waited for somebody to ask nicely.",
        Locked = "THE SAFE\nThree wheels, no key, and no idea.\nLEDGER writes everything down, though.";
    internal const string TenReps = "TEN\nThe engine that stood here lifted eight megawatts.\nYou are getting there.";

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
