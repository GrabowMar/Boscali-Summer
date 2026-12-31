namespace BoscaliSummer.Core.Ai.Chatter;

// How one channel's radio sounds on the shared bus: band, grit, a static bed while keyed, and its key-up/squelch family.
internal readonly struct ChatterBusProfile
{
    public readonly float HighPassHz, LowPassHz, Distortion, HissLevel;
    public readonly string BedId;
    public readonly string Family;
    public readonly string KeyId, TailId;

    public ChatterBusProfile(float highPassHz, float lowPassHz, float distortion, float hissLevel, string bedId, string family)
    {
        HighPassHz = highPassHz;
        LowPassHz = lowPassHz;
        Distortion = distortion;
        HissLevel = hissLevel;
        BedId = bedId;
        Family = family;
        KeyId = "radio-keyup-" + family;
        TailId = "radio-tail-" + family;
    }

    // In ChatterChannel order: Awacs, Ground, Naval, Command, Tower, Wing, Allied, Enemy.
    private static readonly ChatterBusProfile[] Table =
    {
        new ChatterBusProfile(250f, 4200f, 0.08f, 0.03f, null, "uhf"),
        new ChatterBusProfile(400f, 3000f, 0.30f, 0.10f, "radio-bed-combat", "fm"),
        new ChatterBusProfile(300f, 3200f, 0.22f, 0.08f, "radio-bed-naval", "vhf"),
        new ChatterBusProfile(300f, 3300f, 0.20f, 0.06f, null, "vhf"),
        new ChatterBusProfile(350f, 3400f, 0.18f, 0.07f, null, "vhf"),
        new ChatterBusProfile(300f, 3800f, 0.12f, 0.04f, null, "uhf"),
        new ChatterBusProfile(320f, 3400f, 0.16f, 0.07f, null, "uhf"),
        new ChatterBusProfile(500f, 2600f, 0.45f, 0.16f, null, "sigint"),
    };

    public static ChatterBusProfile For(ChatterChannel channel) => Table[(int)channel];

    // How badly the speaker's own radio is failing (0 to 1): last words come from a burning aircraft or a sinking ship.
    public static float Strain(string evt) =>
        evt == null ? 0f
        : evt.EndsWith(".lastwords", System.StringComparison.Ordinal) || evt == "command.shiplost" ? 1f
        : evt == "wing.damaged" || evt == "command.carrierevac" ? 0.6f : 0f;
}
