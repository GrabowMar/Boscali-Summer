namespace BoscaliSummer.Features.Theater.Presentation;

internal sealed class EncyclopediaDocEntry
{
    public readonly string Code;
    public readonly string Title;
    public readonly string Body;

    public EncyclopediaDocEntry(string code, string title, string body)
    {
        Code = code;
        Title = title;
        Body = body;
    }
}

/// <summary>
/// The written articles of the in-game encyclopedia: World lore on supply, airbases and events, and the Field Manual on
/// theatre command, economy and operations.
/// </summary>
internal static class EncyclopediaDocs
{
    public static readonly EncyclopediaDocEntry[] World =
    {
        new EncyclopediaDocEntry(
            "DIRECTORATE / 01",
            "THE FIELD DESK",
            "A cockpit receives only the last sentence of a longer report. Before a dispatch reaches the wire, a convoy clerk has counted the missing trucks and an airbase has revised its stores. The Field Desk collects those reports. Its live wire tells crews what changed. Its archive lists every aircraft, ground unit, ship, structure, weapon, and theater event."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 02",
            "SUPPLY AND DISTANCE",
            "Every forward push costs fuel, axles, spare turbines, and radio clearance. A convoy cut on a coastal causeway does not stop the front at once. Two rotations later it shows up as stalled staging, dry magazines, and higher support costs on the OPS board."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 03",
            "AIRBASES",
            "Airbases hold the repair shops, depots, and ground-route hubs that supply adjacent fronts. Holding a forward strip shifts theater momentum. Losing one forces rear commanders to spend command pool to keep their remaining corridors open."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 04",
            "NATIONAL EVENTS",
            "War bond drives, sanctions, dock strikes, and emergency appropriations change what headquarters can afford before the next factory cycle closes. When theater momentum tilts, national cabinets intervene with Superevents that change pool income, readiness, supply, or OPS cost."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 05",
            "SPACE AND CYBER",
            "Low-orbit reconnaissance satellites pass overhead on fixed orbital windows. Ground stations, EW trucks, and forward operating bases turn theater pool into jamming domes, recon sweeps, and precision fires. These work only while crews keep the sites alive."),
    };

    public static readonly EncyclopediaDocEntry[] Manual =
    {
        new EncyclopediaDocEntry(
            "FIELD MANUAL / 01",
            "RECOGNITION ENCYCLOPEDIA",
            "The five hardware shelves read from the live Nuclear Option encyclopedia: Aircraft, Ground, Naval, Structures, and Ordnance. They include the Boscali Summer aircraft and weapons. Every bar compares a figure with the highest entry on that shelf, with the rank on the right, such as #1/N. Drag across the 3D recognition plate to orbit the scale model, or click 3-QTR, PORT, PLAN, or HEAD-ON for orthographic views."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 02",
            "WORLD EVENTS & SUPEREVENTS",
            "One theater event runs at a time and applies supply, pool income, readiness, defense, or OPS cost modifiers across the war model. Minor and Medium events rotate. When theater momentum tilts, the director can escalate to a Superevent, which has larger modifiers and a top-of-screen bulletin. FAC > POLITICS lists the live event and its clock beside every other modifier in force. The event dossiers here cover every event."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 03",
            "THEATER COMMAND & DOCTRINE",
            "Open STR > COMMAND to inspect every front, take the Commander seat, set national doctrine (Total War, Fortress, or Shadow War), issue front directives (Advance, Hold, Defend), designate objectives or air assaults, and transfer regiments between fronts. STR > INTEL tracks balance-of-forces bars, enemy front postures, and every active theater modifier."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 04",
            "FACTION ECONOMY, POLITICS & ORDER OF BATTLE",
            "FAC is your national dashboard. Economy tracks war treasury, funds, and airbase stores. Politics shows national morale, war weariness, every active modifier including the live theater event, and cabinet mandates. Order of Battle lists live and lost aircraft, vehicles, ships, and structures across the theater."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 05",
            "OPERATIONS & FORWARD BASES",
            "OPS manages your Forward Operating Base (FOB) and four support types: Space (orbital recon, GMTI, ASAT, Tungsten Rod), Cyber (radar jamming, air defense network disruption), SOF (lasers and sabotage), and Fires (tube and rocket salvos). Deploy a FOB on friendly ground, upgrade branch modules, or toggle sandbox OPS without a FOB in settings."),
    };
}
