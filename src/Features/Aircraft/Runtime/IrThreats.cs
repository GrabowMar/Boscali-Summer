using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Incoming IR missiles for the self-protection lasers, from the game's own warning list of the aircraft.
/// (Aircraft.onRegisterMissile only ever tells the shooter about its own missiles.)
/// </summary>
internal static class IrThreats
{
    internal static Missile Nearest(Aircraft aircraft, Vector3 from, float range, HashSet<int> blinded, out float bestDist)
    {
        bestDist = range;
        Missile best = null;
        MissileWarning warning = aircraft != null ? aircraft.GetMissileWarningSystem() : null;
        if (warning == null) return null;
        foreach (Missile m in warning.knownMissiles)
        {
            if (m == null || m.disabled || blinded.Contains(m.GetInstanceID()) || !IsIrSeeker(m, out _)) continue;
            float dist = Vector3.Distance(from, m.transform.position);
            if (dist >= bestDist) continue;
            bestDist = dist;
            best = m;
        }
        return best;
    }

    internal static bool IsIrSeeker(Missile m, out IRSeeker irSeeker)
    {
        irSeeker = null;
        if (m == null) return false;
        if (GameRefs.NativeCore.MissileSeekerFieldRef != null &&
            GameRefs.NativeCore.MissileSeekerFieldRef(m) is IRSeeker found)
        {
            irSeeker = found;
            return true;
        }
        string seekerType = m.GetSeekerType();
        return !string.IsNullOrEmpty(seekerType) && seekerType.IndexOf("IR", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
