using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>One piece of war news as a viewer hears it: a HUD line, a radio line, or both.</summary>
internal readonly struct WarNotice
{
    public readonly HudTone Tone;
    public readonly string Key, Text, Radio;

    public WarNotice(string key, HudTone tone, string text, string radio)
    {
        Key = key;
        Tone = tone;
        Text = text;
        Radio = radio;
    }
}

internal static class WarNotices
{
    /// <summary>
    /// A town or base changed hands. An airbase is neutral for a moment before the other side takes it, so both the
    /// old and the new owner decide the words.
    /// </summary>
    public static WarNotice Capture(int zoneId, string name, byte before, byte owner, byte local)
    {
        string key = "war:cap:" + zoneId + ":" + owner;
        if (owner == local) return new WarNotice(key, HudTone.Ready, name + " SECURED!", name + " captured by our ground forces.");
        if (before == local)
            return new WarNotice(key, HudTone.Warning, name + " LOST!",
                owner == 0 ? "We lost " + name + "." : "Hostile forces captured " + name + ".");
        return owner == 0
            ? new WarNotice(key, HudTone.Info, name + ": ENEMY DRIVEN OUT", "The enemy no longer holds " + name + ". Nobody holds it yet.")
            : new WarNotice(key, HudTone.Caution, "ENEMY HOLDS " + name, "Enemy forces took " + name + ".");
    }
}
