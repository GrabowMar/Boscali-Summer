using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>A plausible flight for the pictures and tests of the displays; never used in the game.</summary>
internal static class CockpitGlassSample
{
    /// <summary>state: 0 calm flight, 1 in trouble, 2 the longest texts and largest numbers.</summary>
    public static GlassData Make(CockpitGlassSpec spec, int state, byte faction = 0)
    {
        var d = new GlassData { Spec = spec, Pages = spec.MakePages(), Faction = faction };
        foreach (GlassPage p in d.Pages) p.Sample(state);
        d.BeginSample();
        d.Pitch = state == 1 ? -14f : 6.5f; d.Roll = state == 1 ? 48f : -11f; d.Heading = state == 2 ? 359.7f : 72f;
        d.PathValid = true; d.PathUp = -3f; d.PathRight = 2f;
        d.Speed = state == 2 ? 640f : 192f; d.Mach = state == 2 ? 1.93f : 0.58f; d.Altitude = state == 2 ? 14875f : 2140f; d.Height = state == 1 ? 48f : state == 2 ? 14820f : 1865f;
        d.Climb = state == 1 ? -21.4f : state == 2 ? 188f : 6.2f; d.Alpha = 5.4f; d.Load = state == 1 ? 8.6f : 1.2f; d.Throttle = 0.82f;
        d.Fuel = state == 1 ? 0.06f : state == 2 ? 1f : 0.68f; d.Endurance = state == 1 ? 310f : state == 2 ? 11520f : 2874f; d.MissionTime = 14f * 3600f + 27f * 60f + 9f;
        d.Gear = spec.NoGear ? GlassGear.None : state == 1 ? GlassGear.Moving : GlassGear.Up;
        d.Imperial = state == 2;
        int n = spec.Key == "BS_UH14Heron" || spec.Key == "BS_KR77Krechet" ? 1 : spec.Key == "BS_CB43Petrel" || spec.Key == "BS_SB91Needletail" ? 4 : spec.Key == "BS_Skylark" ? 4 : spec.Key == "BS_Megaplane" || spec.Key == "BS_HC90Albatross" ? 8 : spec.Key == Ff12Domain.JsonKey ? 7 : 2;
        d.EngineCount = n;
        for (int i = 0; i < n; i++) d.Engines[i] = new GlassEngine { Rpm = state == 2 ? 1f : 0.88f, Thrust = state == 2 ? 1f : 0.74f + 0.02f * i };
        if (state == 1) d.Engines[n - 1] = new GlassEngine { Rpm = 0.03f, Thrust = 0f, Failed = true };
        string[] names = { "30MM GUN", "AAM-29 SCYTHE", "AGM-48", "GPO-2P", "ARAD-116", "PAB-250" };
        int stores = state == 2 ? 14 : 5;
        d.StoreCount = stores;
        for (int i = 0; i < stores; i++)
            d.Stores[i] = new GlassStore { Name = state == 2 && i > 0 ? "TEMPEST 35 MM" : names[i % 6], Full = i == 0 ? 500 : 4, Count = i == 0 ? 412 : state == 1 && i > 2 ? 0 : 3, Selected = i == (state == 2 ? 12 : 1) };
        float[] mx = { 0f, 0.3f, 0.45f, 0.2f, 0.12f }, my = { 0.4f, 0f, -0.08f, 0.02f, -0.1f };
        for (int i = 0; i < 5; i++)
            for (int side = -1; side <= 1; side += 2) d.Marks[d.MarkCount++] = new GlassStorePlace { X = side * mx[i], Y = my[i], Store = i };
        d.Countermeasure = state == 2 ? "RADAR JAMMER" : "FLARES";
        d.CountermeasureCount = state == 1 ? 0 : 48;
        d.PartCount = 6;
        float[] xs = { 0f, -0.4f, 0.4f, 0f, -0.15f, 0.15f }, ys = { 0.5f, -0.1f, -0.1f, 0f, -0.7f, -0.7f };
        string[] parts = { "COCKPIT", "WING L", "WING R", "FUSELAGE", "TAIL L", "TAIL R" };
        for (int i = 0; i < 6; i++) d.Parts[i] = new GlassPart { X = xs[i], Y = ys[i], Health = 1f, Name = parts[i] };
        if (state == 1) { d.Parts[2].Health = 0.31f; d.Parts[4].Health = 0.62f; d.Parts[5].Lost = true; d.Parts[5].Health = 0f; }
        d.Row("BUS", state == 1 ? "STANDBY" : "MAIN", state == 1 ? GlassLevel.Caution : GlassLevel.Normal);
        d.Row("RADAR SIZE", 0.012f, "M2", 3);
        d.Row("COOLING", 64f, "%", 0, GlassLevel.None, 0.64f);
        if (state == 2) for (int i = 0; i < 4; i++) d.Row("CROSS SHAFT", "RELEASED", GlassLevel.Warning);
        if (state == 1)
        {
            d.Threat(-118f, 6200f);
            d.Threat(-131f, 2400f, 4.2f);
            d.Alert(GlassLevel.Caution, "FUEL LOW");
            d.Alert(GlassLevel.Warning, "MISSILE");
            d.Alert(GlassLevel.Caution, "TAIL R LOST");
            d.Alert(GlassLevel.Warning, "ENGINE OUT");
        }
        if (state == 2) for (int i = 0; i < 8; i++) d.Alert(GlassLevel.Caution, "WINGS FOLDED");
        return d;
    }
}
