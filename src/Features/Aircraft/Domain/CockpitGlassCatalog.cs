namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Every aircraft with displays. The tests go through this list and compare it with the hangar.</summary>
internal static class CockpitGlassCatalog
{
    public static readonly CockpitGlassSpec[] All =
    {
        Cb43Glass.Spec,
        Ch56Glass.Spec,
        Fs76Glass.Spec,
        Hx42Glass.Spec,
        Jf45Glass.Spec,
        Km24Glass.Spec,
        Kr37Glass.Spec,
        MegaplaneGlass.Spec,
        NightjarGlass.Spec,
        PalagliderGlass.Spec,
        Rh68Glass.Spec,
        Sb91Glass.Spec,
        SkylarkGlass.Spec,
        Sv78Glass.Spec,
        Uh14Glass.Spec,
        Vx77Glass.Spec,
    };

    /// <summary>Aircraft without a cockpit: the glider's pilot has at most a single instrument, the drones have nobody aboard.</summary>
    public static readonly string[] NoCockpit = { "BS_Palaglider", "BS_TR59Thunderhead", "BS_QV7Lancehead" };

    public static CockpitGlassSpec Find(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return All[i];
        return null;
    }
}
