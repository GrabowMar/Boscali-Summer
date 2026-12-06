using System;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Calls;

internal static class AllocationRules
{
    private const float Slack = 0.001f;

    public static bool CanAfford(float balance, float cost) =>
        float.IsFinite(balance) && float.IsFinite(cost) && cost >= 0f && balance + Slack >= cost;

    public static float AfterSpend(float balance, float cost) => Math.Max(0f, balance - cost);

    public static float AfterRefund(float balance, float amount) => balance + Math.Max(0f, amount);
}

internal enum ArmStep : byte { Armed, Fire, Bounce }

internal sealed class ArmState
{
    public const float ArmSeconds = 30f;
    public const float MinFireGap = 0.4f;

    private float armedAt;

    public SupportActionId? Armed { get; private set; }

    public ArmStep Press(SupportActionId id, float now)
    {
        if (Armed == id && now - armedAt < MinFireGap) return ArmStep.Bounce;
        if (Armed == id && now - armedAt <= ArmSeconds) return ArmStep.Fire;
        Armed = id;
        armedAt = now;
        return ArmStep.Armed;
    }

    public bool Tick(float now)
    {
        if (Armed == null || now - armedAt <= ArmSeconds) return false;
        Armed = null;
        return true;
    }

    public void Clear() => Armed = null;
}

internal enum AimSource : byte { None, Pod, Map, Team }

internal static class Aim
{
    public static AimSource Pick(bool hasPod, bool hasMap, bool hasTeam) =>
        hasPod ? AimSource.Pod : hasMap ? AimSource.Map : hasTeam ? AimSource.Team : AimSource.None;

    public static string Label(AimSource source) =>
        source == AimSource.Pod ? "AIM: POD" : source == AimSource.Map ? "AIM: MAP" : source == AimSource.Team ? "AIM: TEAM" : "AIM: NONE";
}

internal sealed class CallRequestTracker
{
    public const float TimeoutSeconds = 3f;

    private float startedAt;

    public bool Pending { get; private set; }
    public int PendingId { get; private set; }
    public float PendingCost { get; private set; }

    public bool Begin(int id, float cost, float now)
    {
        if (Pending) return false;
        Pending = true;
        PendingId = id;
        PendingCost = cost;
        startedAt = now;
        return true;
    }

    public bool Resolve(int id)
    {
        if (!Pending || id != PendingId) return false;
        Pending = false;
        return true;
    }

    public bool Tick(float now, out float refund)
    {
        refund = 0f;
        if (!Pending || now - startedAt < TimeoutSeconds) return false;
        Pending = false;
        refund = PendingCost;
        return true;
    }

    public void Clear() => Pending = false;
}

internal sealed class TaskedIntent
{
    private int postId, mirrorGeneration, callGeneration;
    private float armedAt;

    public int PostId => postId;

    public ArmStep Press(int post, int mirrorGen, int callGen, float now)
    {
        if (post <= 0) { Clear(); return ArmStep.Armed; }
        if (postId == post && mirrorGeneration == mirrorGen && callGeneration == callGen && now - armedAt <= ArmState.ArmSeconds)
        {
            Clear();
            return ArmStep.Fire;
        }
        postId = post; mirrorGeneration = mirrorGen; callGeneration = callGen; armedAt = now;
        return ArmStep.Armed;
    }

    public bool Tick(float now)
    {
        if (postId == 0 || now - armedAt <= ArmState.ArmSeconds) return false;
        Clear();
        return true;
    }

    public bool Revalidate(int mirrorGen, int callGen)
    {
        if (postId == 0 || (mirrorGeneration == mirrorGen && callGeneration == callGen)) return false;
        Clear();
        return true;
    }

    public void Clear() { postId = 0; mirrorGeneration = callGeneration = 0; }
}

internal readonly struct PriceInputs
{
    public readonly bool Degraded;
    public readonly string DegradedReason;
    public readonly bool Exploit;
    public readonly float EventMultiplier;
    public readonly float Scale;

    public PriceInputs(bool degraded, string degradedReason, bool exploit, float eventMultiplier, float scale)
    {
        Degraded = degraded;
        DegradedReason = degradedReason;
        Exploit = exploit;
        EventMultiplier = eventMultiplier;
        Scale = scale;
    }
}

internal readonly struct CallQuote
{
    public readonly int Cost;
    public readonly string Reason;

    public CallQuote(int cost, string reason)
    {
        Cost = cost;
        Reason = reason;
    }
}

internal static class CallPricing
{
    public const float DegradedFactor = 0.40f, ExploitFactor = -0.25f;

    public static CallQuote Quote(int rung, in PriceInputs p)
    {
        float ev = FrontRules.Sane(p.EventMultiplier);
        float price = CallSheet.BasePrice(rung)
            * (p.Degraded ? 1f + DegradedFactor : 1f)
            * (p.Exploit ? 1f + ExploitFactor : 1f)
            * ev * FrontRules.Sane(p.Scale);
        int cost = Math.Max(1, (int)Math.Round(price, MidpointRounding.AwayFromZero));

        string reason = "";
        float best = 0.005f;
        if (p.Degraded) Consider(DegradedFactor, string.IsNullOrEmpty(p.DegradedReason) ? "DEGRADED" : p.DegradedReason, ref best, ref reason);
        if (p.Exploit) Consider(ExploitFactor, "EXPLOIT", ref best, ref reason);
        Consider(ev - 1f, "EVENT", ref best, ref reason);
        return new CallQuote(cost, reason);
    }

    private static void Consider(float modifier, string label, ref float best, ref string reason)
    {
        float size = Math.Abs(modifier);
        if (size < best) return;
        best = size;
        int percent = (int)Math.Round(size * 100f, MidpointRounding.AwayFromZero);
        reason = (modifier > 0f ? "+" : "-") + percent + " % " + label;
    }
}

internal enum CallRefusal : byte
{
    None, LowCredit, Cooldown, Locked, FriendliesClose, OutOfRange, NoAim, Offline, Busy, Timeout, Unavailable
}

internal static class CallWords
{
    public static string Refusal(CallRefusal r, int need = 0, int seconds = 0, string unlock = null)
    {
        switch (r)
        {
            case CallRefusal.None: return "";
            case CallRefusal.LowCredit: return "NEGATIVE: LOW ALLOCATION — NEED " + need;
            case CallRefusal.Cooldown: return "NEGATIVE: COOLDOWN — WAIT " + Math.Max(0, seconds) + "s";
            case CallRefusal.Locked: return "NEGATIVE: LOCKED — " + (string.IsNullOrEmpty(unlock) ? "PERK NOT AUTHORISED" : unlock);
            case CallRefusal.FriendliesClose: return "NEGATIVE: FRIENDLIES CLOSE — MOVE THE AIM";
            case CallRefusal.OutOfRange: return "NEGATIVE: OUT OF RANGE — AIM CLOSER";
            case CallRefusal.NoAim: return "NEGATIVE: NO AIM — DESIGNATE OR RIGHT-CLICK MAP";
            case CallRefusal.Offline: return "NEGATIVE: OPS OFFLINE — WAIT FOR THE HOST LINK";
            case CallRefusal.Busy: return "NEGATIVE: LINE BUSY — STAND BY";
            case CallRefusal.Timeout: return "NEGATIVE: NO ANSWER — THE HOST DID NOT REPLY";
            default: return "NEGATIVE: UNAVAILABLE — TRY ANOTHER CALL";
        }
    }
}
