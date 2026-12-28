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
            "Directorate / 01",
            "The field desk",
            "A cockpit receives only the last sentence of a longer report. Before a dispatch reaches the wire, a convoy clerk has counted the missing trucks and an airbase has revised its stores. The Field Desk collects those reports. Its live wire tells crews what changed. Its archive lists every aircraft, ground unit, ship, structure, weapon, and theater event."),

        new EncyclopediaDocEntry(
            "Directorate / 02",
            "Supply and distance",
            "Every forward push costs fuel, axles, spare turbines, and radio clearance. A convoy cut on a coastal causeway does not stop the front at once. Two rotations later it shows up as stalled staging, dry magazines, and higher support costs on the OPS board."),

        new EncyclopediaDocEntry(
            "Directorate / 03",
            "Airbases",
            "Airbases hold the repair shops, depots, and ground-route hubs that supply adjacent fronts. Holding a forward strip shifts theater momentum. Losing one forces rear commanders to spend command pool to keep their remaining corridors open."),

        new EncyclopediaDocEntry(
            "Directorate / 04",
            "National events",
            "War bond drives, sanctions, dock strikes, and emergency appropriations change what headquarters can afford before the next factory cycle closes. When theater momentum tilts, national cabinets intervene with Superevents that change pool income, readiness, supply, or OPS cost."),

        new EncyclopediaDocEntry(
            "Directorate / 05",
            "Space and cyber",
            "Low-orbit reconnaissance satellites pass overhead on fixed orbital windows. Ground stations, EW trucks, and forward operating bases turn theater pool into jamming domes, recon sweeps, and precision fires. These work only while crews keep the sites alive."),
    };

    public static readonly EncyclopediaDocEntry[] Manual =
    {
        new EncyclopediaDocEntry(
            "Field manual / 01",
            "Recognition encyclopedia",
            "The five hardware shelves read from the live Nuclear Option encyclopedia: Aircraft, Ground, Naval, Structures, and Ordnance. They include the Boscali Summer aircraft and weapons. Every bar compares a figure with the highest entry on that shelf, with the rank on the right, such as #1/N. Drag across the 3D recognition plate to orbit the scale model, or click 3-QTR, PORT, PLAN, or HEAD-ON for orthographic views."),

        new EncyclopediaDocEntry(
            "Field manual / 02",
            "World events & superevents",
            "One theater event runs at a time and applies supply, pool income, readiness, defense, or OPS cost modifiers across the war model. Minor and Medium events rotate. When theater momentum tilts, the director can escalate to a Superevent, which has larger modifiers and a top-of-screen bulletin. FAC > POLITICS lists the live event and its clock beside every other modifier in force. The event dossiers here cover every event."),

        new EncyclopediaDocEntry(
            "Field manual / 03",
            "Theater command & doctrine",
            "STR lists the towns your side has to hold and the ones it can take next. The staff fights for all of them by itself. Pick a town to order an attack, a defense or a withdrawal, to have it left alone, or to make it the main effort; every town without an order stays with the staff. The map shows known enemy ground strength in warm colors, your own in blue, and the reach of known SAM sites as outlines. STR > HQ & INTEL has the national doctrine (Total War, Fortress, or Shadow War) and the balance of forces."),

        new EncyclopediaDocEntry(
            "Field manual / 04",
            "Faction economy, politics & order of battle",
            "FAC is your national dashboard. Economy tracks war treasury, funds, and airbase stores. Politics shows national morale, war weariness, every active modifier including the live theater event, and cabinet mandates. Order of Battle lists live and lost aircraft, vehicles, ships, and structures across the theater."),

        new EncyclopediaDocEntry(
            "Field manual / 05",
            "Operations & forward bases",
            "OPS manages your Forward Operating Base (FOB) and four support types: Space (orbital recon, GMTI, ASAT, Tungsten Rod), Cyber (radar jamming, air defense network disruption), SOF (lasers and sabotage), and Fires (tube and rocket salvos). Deploy a FOB on friendly ground, upgrade branch modules, or toggle sandbox OPS without a FOB in settings."),
    };
}
