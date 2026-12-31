namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Every aircraft with displays. The tests go through this list and compare it with the hangar.</summary>
internal static class CockpitGlassCatalog
{
    public static readonly CockpitGlassSpec[] All =
    {
        BoscalloonGlass.Spec,
        Cb43Glass.Spec,
        Ch56Glass.Spec,
        Fs76Glass.Spec,
        Hc90Glass.Spec,
        Hx42Glass.Spec,
        Jf45Glass.Spec,
        Fs83Glass.Spec,
        Km24Glass.Spec,
        Kr37Glass.Spec,
        Kr41Glass.Spec,
        Kr77Glass.Spec,
        MegaplaneGlass.Spec,
        NightjarGlass.Spec,
        PalagliderGlass.Spec,
        Rh68Glass.Spec,
        Sb91Glass.Spec,
        Sf92Glass.Spec,
        Ff12Glass.Spec,
        SkylarkGlass.Spec,
        Sv78Glass.Spec,
        Uh14Glass.Spec,
        Vx77Glass.Spec,
    };

    /// <summary>Aircraft without a cockpit: the drones have nobody aboard.</summary>
    public static readonly string[] NoCockpit = { "BS_TR59Thunderhead", "BS_QV7Lancehead" };

    /// <summary>Aircraft ported from feat/fs9-lawin with their own cockpits; pending standard glass display specs.</summary>
    public static readonly string[] LegacyCockpit = { "BS_FS9Lawin", "BS_UC48Bustard" };

    public static CockpitGlassSpec Find(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return All[i];
        return null;
    }
}
