using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>Mod HUD blocks that take part in the start-up, in the order the game's unfold reaches them (clockwise from nine o'clock).</summary>
internal enum HudBootPart { Cues, Stores, Systems, Scope, Airframe }

internal enum HudBootMode { Live, Dark, Game, Sweep }

/// <summary>Start-up timings. The unfold and the pulse are the game's own (PhysicalLoadingScreen, BootHandler, 0.35); the sweep is the mod's.</summary>
internal static class HudBootRules
{
    public const int Parts = 5;
    public const float StartScale = 0.001f;
    public const float UnfoldS = 0.2f;
    public const float PulseHalfS = 0.075f;
    public const float PulseLow = 0.25f;
    public const float SweepLeadS = 0.1f;
    public const float SweepStaggerS = 0.1f;
    /// <summary>A block goes on drawing its lines and words after the unfold has reached it.</summary>
    public const float DrawS = 0.55f;
    // A cancelled game unfold leaves its loading screen up; past this the mod stops following it.
    public const float GameLimitS = 30f;

    /// <summary>The game's unfold curve, 1 - (1 - p)^3.</summary>
    public static float Ease(float p) => float.IsFinite(p) ? AvEase.EaseOutCubic(p) : (float.IsPositiveInfinity(p) ? 1f : 0f);

    /// <summary>Alpha after a block lands: two dips to a quarter, the way the game switches its cockpit screens on.</summary>
    public static float Pulse(float since)
    {
        if (!(since >= 0f) || since >= 4f * PulseHalfS) return 1f;
        float phase = since / PulseHalfS;
        int step = (int)phase;
        float f = phase - step;
        return step % 2 == 0 ? 1f + (PulseLow - 1f) * f : PulseLow + (1f - PulseLow) * f;
    }

    public static float SweepReveal(int slot, float age) => Ease((age - SweepLeadS - slot * SweepStaggerS) / UnfoldS);

    /// <summary>How far an app has grown from the game's start scale to its rest scale of one.</summary>
    public static float RevealOfScale(float scale) =>
        float.IsFinite(scale) ? AvEase.InverseLerp(StartScale, 1f, scale) : (float.IsPositiveInfinity(scale) ? 1f : 0f);
}

/// <summary>
/// Per-block reveal of the mod HUD start-up: dark while the game holds its HUD, following the game's unfold while it runs,
/// otherwise the mod's own sweep (air starts, EMP recovery). Parts missing from <c>present</c> are never held back.
/// </summary>
internal sealed class HudBootTimeline
{
    private readonly float[] reveal = new float[HudBootRules.Parts];
    private readonly float[] landedAt = new float[HudBootRules.Parts], startedAt = new float[HudBootRules.Parts];
    private int aircraft, present;
    private float sweepFrom;

    public HudBootTimeline() => Reset();

    public HudBootMode Mode { get; private set; }

    /// <summary>One bit per part that finished unfolding on the last update.</summary>
    public int Landed { get; private set; }

    /// <summary>False while the game holds or unfolds its own HUD: the mod's symbology around the game's centre waits for it.</summary>
    public bool SymbologyUp { get; private set; }

    public void Reset()
    {
        aircraft = 0;
        Landed = 0;
        SymbologyUp = true;
        Rest();
    }

    /// <param name="gameReveal">Per part, how far the game's unfold has grown its proxy; negative when the part has none.</param>
    public void Update(float now, bool enabled, int aircraftId, int presentMask, bool gameHolding, bool gameRunning, bool emp, float[] gameReveal)
    {
        Landed = 0;
        present = presentMask;
        SymbologyUp = !enabled || !(gameHolding || gameRunning);
        if (aircraftId != aircraft)
        {
            aircraft = aircraftId;
            Start(now);
        }
        if (!enabled || aircraftId == 0)
        {
            Rest();
            return;
        }
        if (gameRunning)
        {
            Mode = HudBootMode.Game;
            for (int i = 0; i < HudBootRules.Parts; i++) Advance(i, gameReveal[i] >= 0f ? gameReveal[i] : 0f, now);
            return;
        }
        if (Mode == HudBootMode.Game)
        {
            for (int i = 0; i < HudBootRules.Parts; i++) Advance(i, 1f, now);
            Mode = HudBootMode.Live;
            return;
        }
        if (gameHolding || emp)
        {
            Mode = HudBootMode.Dark;
            Clear();
            return;
        }
        if (Mode == HudBootMode.Dark) Start(now);
        if (Mode != HudBootMode.Sweep) return;

        bool done = true;
        for (int i = 0, slot = 0; i < HudBootRules.Parts; i++)
        {
            if (!Has(i)) continue;
            Advance(i, HudBootRules.SweepReveal(slot++, now - sweepFrom), now);
            done &= reveal[i] >= 1f;
        }
        if (done) Mode = HudBootMode.Live;
    }

    public float Reveal(HudBootPart part) => Has((int)part) ? reveal[(int)part] : 1f;

    public float Alpha(HudBootPart part, float now)
    {
        int i = (int)part;
        if (!Has(i)) return 1f;
        return landedAt[i] > float.NegativeInfinity ? HudBootRules.Pulse(now - landedAt[i]) : reveal[i];
    }

    /// <summary>How much of a block has drawn itself: every line, ring and word grows from nothing to its full length.</summary>
    public float Drawn(HudBootPart part, float now)
    {
        int i = (int)part;
        return !Has(i) ? 1f : startedAt[i] > float.NegativeInfinity ? HudBootRules.Ease((now - startedAt[i]) / HudBootRules.DrawS) : reveal[i];
    }

    /// <summary>The board flies out with its first block, as each of the game's apps grows out of the HUD centre.</summary>
    public float BoardReveal()
    {
        float most = -1f;
        for (int i = (int)HudBootPart.Stores; i < HudBootRules.Parts; i++)
            if (Has(i) && reveal[i] > most) most = reveal[i];
        return most < 0f ? 1f : most;
    }

    /// <summary>Seconds since the systems block landed, which starts the lamp test; negative before that.</summary>
    public float LampAge(float now)
    {
        int i = (int)HudBootPart.Systems;
        return Has(i) && landedAt[i] > float.NegativeInfinity ? now - landedAt[i] : -1f;
    }

    private bool Has(int i) => (present >> i & 1) != 0;

    private void Advance(int i, float value, float now)
    {
        if (Has(i) && value > 0f && float.IsNegativeInfinity(startedAt[i])) startedAt[i] = now;
        if (Has(i) && reveal[i] < 1f && value >= 1f)
        {
            landedAt[i] = now;
            Landed |= 1 << i;
        }
        reveal[i] = value;
    }

    private void Start(float now)
    {
        Mode = HudBootMode.Sweep;
        sweepFrom = now;
        Clear();
    }

    private void Clear()
    {
        for (int i = 0; i < HudBootRules.Parts; i++)
        {
            reveal[i] = 0f;
            landedAt[i] = startedAt[i] = float.NegativeInfinity;
        }
    }

    private void Rest()
    {
        Mode = HudBootMode.Live;
        for (int i = 0; i < HudBootRules.Parts; i++)
        {
            reveal[i] = 1f;
            landedAt[i] = startedAt[i] = float.NegativeInfinity;
        }
    }
}
