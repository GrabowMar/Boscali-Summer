using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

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

/// <summary>
/// Words the HUD line and radio message for a captured, lost or neutral town or base, as seen from the viewer's own side,
/// and gives unnamed towns a sector name.
/// </summary>
internal static class WarNotices
{
    public static string ZoneName(in WarZoneView zone) =>
        string.IsNullOrEmpty(zone.Name) ? "Sector " + zone.Id.ToString(CultureInfo.InvariantCulture) : zone.Name;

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

/// <summary>Follows the attacks on the map and says when one starts, when ours fails and when ours is called off.</summary>
internal sealed class OffensiveNews
{
    private readonly struct Seen
    {
        public readonly WarOffensivePhase Phase;
        public readonly byte Side;
        public readonly int TargetId;

        public Seen(WarOffensivePhase phase, byte side, int targetId)
        {
            Phase = phase;
            Side = side;
            TargetId = targetId;
        }
    }

    private readonly Dictionary<int, Seen> seen = new Dictionary<int, Seen>(8);
    private readonly List<int> gone = new List<int>(8);

    public void Reset() => seen.Clear();

    /// <summary>Appends what is new since the last look. The first look after a reset returns what is already going on.</summary>
    public void Look(in WarSnapshotView snap, byte local, List<WarNotice> news)
    {
        gone.Clear();
        foreach (int id in seen.Keys) gone.Add(id);

        for (int i = 0; i < snap.Offensives.Count; i++)
        {
            WarOffensiveView o = snap.Offensives[i];
            gone.Remove(o.Id);
            bool had = seen.TryGetValue(o.Id, out Seen was);
            bool ours = o.Side == local;
            if (WarMapRoute.TryNext(in snap, o.Side, o.PathZoneIds, out _, out WarZoneView target))
            {
                string town = WarNotices.ZoneName(in target);
                if ((o.Phase == WarOffensivePhase.BuildUp || o.Phase == WarOffensivePhase.Attack) && (!had || was.Phase != o.Phase))
                {
                    string kind = o.IsAirAssault ? "AIR ASSAULT" : o.Phase == WarOffensivePhase.Attack ? "OFFENSIVE" : "BUILDUP";
                    news.Add(new WarNotice("war:off:" + o.Id + ":" + o.Phase, ours ? HudTone.Ready : HudTone.Caution,
                        (ours ? "OUR " : "HOSTILE ") + kind + ": " + town,
                        (ours ? "Friendly " : "Enemy ") + kind.ToLowerInvariant() + " targeting " + town + "."));
                }
                else if (ours && had && was.Phase == WarOffensivePhase.Attack && o.Phase == WarOffensivePhase.Exhausted)
                    news.Add(new WarNotice("war:off:" + o.Id + ":failed", HudTone.Caution, "OUR ATTACK ON " + town + " FAILED",
                        "Our attack on " + town + " has failed. The force is regrouping."));
            }
            seen[o.Id] = new Seen(o.Phase, o.Side, target.Id);
        }

        // An attack that is struck off before it went in says nothing by itself.
        for (int i = 0; i < gone.Count; i++)
        {
            Seen was = seen[gone[i]];
            seen.Remove(gone[i]);
            if (was.Side != local || was.Phase != WarOffensivePhase.BuildUp || StillAimedAt(local, was.TargetId) ||
                !WarMapRoute.TryZone(in snap, was.TargetId, out WarZoneView target) || target.Owner == local) continue;
            string town = WarNotices.ZoneName(in target);
            news.Add(new WarNotice("war:off:" + gone[i] + ":off", HudTone.Info, "OUR ATTACK ON " + town + " CALLED OFF",
                "Our attack on " + town + " was called off before it went in."));
        }
    }

    // Mounted anew on the same town: that is not called off.
    private bool StillAimedAt(byte side, int zoneId)
    {
        foreach (Seen s in seen.Values)
            if (s.Side == side && s.TargetId == zoneId) return true;
        return false;
    }
}
