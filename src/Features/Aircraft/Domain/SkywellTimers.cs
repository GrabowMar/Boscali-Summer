using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// A resend or late join changes the receiver's time origin. Advance both clocks
// from the original sample, without accumulating rounding across resends.
internal readonly struct SkywellTimers
{
    internal readonly float Age, CooldownLeft;
    internal ushort StateTenths => (ushort)Math.Clamp(MathF.Round(Age * 10f), 0f, 65535f);
    internal byte CooldownSeconds => (byte)MathF.Ceiling(CooldownLeft);

    internal SkywellTimers(ushort stateTenths, byte cooldown, bool paused, float sampledAt, float now)
    {
        float elapsed = Math.Max(0f, now - sampledAt);
        Age = stateTenths / 10f + (paused ? 0f : elapsed);
        CooldownLeft = Math.Max(0f, cooldown - elapsed);
    }
}
