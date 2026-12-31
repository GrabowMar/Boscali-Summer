using System;
using System.Globalization;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum SpeedbrakeTrigger
{
    None = 0,
    Left = 1,
    Right = 2,
}

/// <summary>
/// Rules for the separate speedbrake (airbrake): when it opens, what throttle value the game's brake code is shown, and
/// which controller axes are the left and right triggers.
/// </summary>
internal static class SpeedbrakeRules
{
    public static bool Managed(bool featureEnabled, bool qolEnabled, bool moduleAllowed, bool localAircraft, bool canHold)
    {
        return featureEnabled && qolEnabled && moduleAllowed && localAircraft && canHold;
    }

    public static bool Deployed(bool managed, bool inputHeld, bool autopilotRequest, bool stockThrottleZero, bool landed = false)
    {
        if (managed) return inputHeld || (!landed && autopilotRequest);
        return stockThrottleZero;
    }

    public static bool ThrottleOverride(bool managed, bool deployed, float throttle, out float replacement)
    {
        if (!managed)
        {
            replacement = throttle;
            return false;
        }

        replacement = deployed ? 0f : (throttle == 0f ? 1f : throttle);
        return replacement != throttle;
    }

    public static SpeedbrakeTrigger TriggerOf(string name)
    {
        if (string.IsNullOrEmpty(name)) return SpeedbrakeTrigger.None;

        ReadOnlySpan<char> span = name.AsSpan().Trim();
        if (span.IsEmpty) return SpeedbrakeTrigger.None;

        if (span.Equals("lt".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            span.Equals("l2".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            span.IndexOf("left trigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            span.IndexOf("left_trigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            span.IndexOf("lefttrigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return SpeedbrakeTrigger.Left;
        }

        if (span.Equals("rt".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            span.Equals("r2".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            span.IndexOf("right trigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            span.IndexOf("right_trigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            span.IndexOf("righttrigger".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return SpeedbrakeTrigger.Right;
        }

        return SpeedbrakeTrigger.None;
    }

    public static void ClassifyTriggerElement(
        string name, string positiveName, string negativeName,
        out SpeedbrakeTrigger positiveSide, out SpeedbrakeTrigger negativeSide)
    {
        positiveSide = TriggerOf(positiveName);
        negativeSide = TriggerOf(negativeName);
        if (negativeSide == positiveSide) negativeSide = SpeedbrakeTrigger.None;
        if (positiveSide == SpeedbrakeTrigger.None && negativeSide == SpeedbrakeTrigger.None)
            positiveSide = TriggerOf(name);
    }
}

internal struct HotasButtonBinding
{
    public string Device;
    public int Button;

    public static bool TryParse(string text, out HotasButtonBinding binding)
    {
        binding = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        int colon = span.LastIndexOf(':');
        if (colon <= 0 || colon >= span.Length - 1) return false;

        ReadOnlySpan<char> deviceSpan = span.Slice(0, colon).Trim();
        ReadOnlySpan<char> buttonSpan = span.Slice(colon + 1).Trim();
        if (deviceSpan.IsEmpty || buttonSpan.IsEmpty) return false;

        for (int i = 0; i < buttonSpan.Length; i++)
        {
            char c = buttonSpan[i];
            if (c < '0' || c > '9') return false;
        }

        if (!int.TryParse(buttonSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int button) || button < 1)
            return false;

        bool any = deviceSpan.Equals("any".AsSpan(), StringComparison.OrdinalIgnoreCase);
        binding.Device = any ? null : deviceSpan.ToString();
        binding.Button = button;
        return true;
    }

    public bool Matches(string deviceName)
    {
        if (Device == null) return true;
        if (string.IsNullOrEmpty(deviceName)) return false;
        return deviceName.IndexOf(Device, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
