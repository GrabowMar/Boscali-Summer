namespace BoscaliSummer.Features.Theater.Presentation.Events;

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

internal static class EncyclopediaDocs
{
    public static readonly EncyclopediaDocEntry[] World =
    {
        new EncyclopediaDocEntry(
            "DIRECTORATE / 01",
            "THE FIELD DESK",
            "A cockpit receives the last sentence of a much longer report. Before a dispatch reaches the wire, a convoy clerk has counted the missing trucks, an airbase has revised its stores, and somebody in the rear has decided whose signature can move the reserve. The Field Desk keeps those fragments together: its live wire tells crews what changed, and its archive keeps every airframe, hull, warhead, and theater decree close enough to examine."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 02",
            "THE PRICE OF DISTANCE",
            "Every forward push is a ledger of fuel, axles, spare turbines, and radio clearance. A convoy cut on a coastal causeway does not stop the front in the same minute — it shows up two rotations later as stalled staging, dry magazines, and higher support costs across the OPS board."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 03",
            "BASES ARE VOTES",
            "Airbases anchor more than concrete and revetments: they hold the repair shops, depots, and ground-route hubs that sustain adjacent fronts. Holding a forward strip shifts theater momentum; losing one forces rear commanders to burn command pool just to keep their remaining corridors open."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 04",
            "THE PUBLIC SIGNAL",
            "Rumors travel faster than tankers. War bond drives, sanctions, dock strikes, and emergency appropriations reshape what headquarters can afford long before the next factory cycle closes. When the theater tilts hard, national cabinets intervene with superevents that surge credit, readiness, or logistics pressure."),

        new EncyclopediaDocEntry(
            "DIRECTORATE / 05",
            "GLASS AND SILICON",
            "Low-orbit reconnaissance satellites pass overhead on fixed orbital windows, not on pilot convenience. Ground stations, EW trucks, and forward operating bases turn abstract theater pool into live jamming domes, recon sweeps, and precision fires — provided crews keep the physical sites alive."),
    };

    public static readonly EncyclopediaDocEntry[] Manual =
    {
        new EncyclopediaDocEntry(
            "FIELD MANUAL / 01",
            "RECOGNITION ENCYCLOPEDIA",
            "The five hardware shelves (Aircraft, Ground, Naval, Structures, Ordnance) read directly from Nuclear Option's live encyclopedia, including modded Boscali Summer airframes and weapons. Every bar compares a figure against the highest entry on that shelf, with rank (#1/N) on the right. Drag directly across the 3D recognition plate to orbit the scale model, or click 3-QTR, PORT, PLAN, or HEAD-ON for orthographic reference angles."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 02",
            "WORLD EVENTS & SUPEREVENTS",
            "One theater event runs at a time and applies real supply, pool income, readiness, defense, or OPS cost modifiers across the war model. Minor and Medium dispatches rotate steadily; when theater momentum tilts, the director can escalate to Superevents with sharper swings and a top-of-screen bulletin. FAC > POLITICS lists the live event and its clock beside every other modifier in force; the event dossiers here cover every authored event."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 03",
            "THEATER COMMAND & DOCTRINE",
            "Open STR > COMMAND to inspect every front, take the Commander seat, set national doctrine (Total War, Fortress, or Shadow War), issue front directives (Advance, Hold, Defend), designate objectives or air assaults, and transfer regiments between fronts. STR > INTEL tracks balance-of-forces bars, enemy front postures, and every active theater modifier."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 04",
            "FACTION ECONOMY, POLITICS & PRODUCTION",
            "FAC consolidates your national dashboard: Economy tracks factory output, manpower, and war treasury; Politics shows morale, every modifier in force (the live theater event among them) and the national focus tree, chosen by the seated commander or AI staff; Production lets you steer industrial allocation across broad armament and economy categories."),

        new EncyclopediaDocEntry(
            "FIELD MANUAL / 05",
            "OPERATIONS & FORWARD BASES",
            "OPS manages your Forward Operating Base and four support lanes: Space (orbital recon, GMTI, ASAT, Tungsten Rod), Cyber (radar jamming, AD network disruption), SOF (lasers and sabotage), and Fires (tube and rocket salvos). Deploy a FOB on friendly ground, upgrade branch modules, or toggle sandbox OPS without FOB in settings."),
    };
}
