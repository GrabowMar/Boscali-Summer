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
/// The written articles of the in-game encyclopedia: World lore on supply and airbases, and the Field Manual on
/// theater command, economy and operations.
/// </summary>
internal static class EncyclopediaDocs
{
    public static readonly EncyclopediaDocEntry[] World =
    {
        new EncyclopediaDocEntry(
            "Directorate / 01",
            "The field desk",
            "A cockpit receives only the last sentence of a longer report. Before a dispatch reaches the wire, a convoy clerk has counted the missing trucks and an airbase has revised its stores. The Field Desk collects those reports and archives every aircraft, ground unit, ship, structure, and weapon."),

        new EncyclopediaDocEntry(
            "Directorate / 02",
            "Supply and distance",
            "Every forward push costs fuel, axles, spare turbines, and radio clearance. A convoy cut on a coastal causeway does not stop the front at once. Two rotations later it shows up as stalled staging, dry magazines, and higher support costs on the OPS board."),

        new EncyclopediaDocEntry(
            "Directorate / 03",
            "Airbases",
            "Airbases hold the repair shops, depots, and ground-route hubs that supply adjacent sectors. Holding a forward strip shifts sector control. Losing one forces rear commanders to spend command pool to keep their remaining corridors open."),

        new EncyclopediaDocEntry(
            "Directorate / 04",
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
            "Strategic sectors & army groups",
            "The map is partitioned into contiguous strategic sectors tied to fuel, munitions, components, nuclear complexes, factories, and supply convoys. STR lists sectors, army groups, and sortie contracts. Select friendly army groups on the map and right-click a sector to garrison, attack, or hold in reserve."),

        new EncyclopediaDocEntry(
            "Field manual / 03",
            "Faction economy & war effort",
            "FAC is your national dashboard. Economy tracks war treasury, funds, sector outputs, and airbase stores. War Effort lists live and lost aircraft, vehicles, ships, and structures across the theater."),

        new EncyclopediaDocEntry(
            "Field manual / 04",
            "Operations & forward bases",
            "OPS manages your Forward Operating Base (FOB) and four support types: Space (orbital recon, GMTI, ASAT, Tungsten Rod), Cyber (radar jamming, air defense network disruption), SOF (lasers and sabotage), and Fires (tube and rocket salvos). Deploy a FOB on friendly ground, upgrade branch modules, or toggle sandbox OPS without a FOB in settings."),
    };
}
