using System.Runtime.CompilerServices;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Game;

/// <summary>An airfield's name and whether this faction can fly from it now. Cheap to ask every frame: the walk over its
/// hangars and aircraft runs at most twice a second for each field.</summary>
internal static class AirfieldState
{
    private sealed class Known
    {
        public FactionHQ Hq;
        public string Name;
        public AirfieldUse Use;
        public float Until;
    }

    private static readonly ConditionalWeakTable<Airbase, Known> known = new();

    /// <summary>Whether the player is choosing a field to spawn at. <c>ShouldShowAirbase</c> alone is not that: the Wing
    /// page and a returning wingman turn it on in flight, where the game ignores a click on an airfield.</summary>
    internal static bool Picking(DynamicMap map) =>
        map != null && map.ShouldShowAirbase() &&
        !(GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled);

    internal static string Name(Airbase field, FactionHQ hq) => Ask(field, hq).Name;

    internal static AirfieldUse Use(Airbase field, FactionHQ hq) => Ask(field, hq).Use;

    private static Known Ask(Airbase field, FactionHQ hq)
    {
        Known k = known.GetOrCreateValue(field);
        float now = Time.unscaledTime;
        if (now < k.Until && k.Hq == hq) return k;
        k.Hq = hq;
        k.Until = now + .5f;
        k.Name = MfdAirbaseFormatter.Format(field);
        k.Use = Read(field, hq);
        return k;
    }

    private static AirfieldUse Read(Airbase field, FactionHQ hq)
    {
        if (field.CurrentHQ != hq) return field.CurrentHQ != null ? AirfieldUse.Enemy : AirfieldUse.Neutral;
        if (field.disabled) return AirfieldUse.OutOfAction;
        if (!field.AnyHangarsAvailable()) return AirfieldUse.NoHangars;
        if (Types(field, null, out _) == 0) return AirfieldUse.NoAircraft;
        foreach (Hangar bay in field.hangars)
            if (bay != null && bay.Available) return AirfieldUse.Open;
        return AirfieldUse.Busy;
    }

    /// <summary>How many aircraft types its owner can take out of it, and whether <paramref name="wanted"/> is one.</summary>
    internal static int Types(Airbase field, AircraftDefinition wanted, out bool has)
    {
        int types = 0;
        has = false;
        foreach (AircraftDefinition type in field.GetAvailableAircraft())
        {
            // An April Fools aircraft stands in the hangars all year, but the game shows it only in its own missions.
            if (type == null || type.NotAllowed(MissionManager.AllowEventContent) || field.CurrentHQ.restrictedAircraft.Contains(type.jsonKey)) continue;
            types++;
            has |= type == wanted;
        }
        return types;
    }
}
