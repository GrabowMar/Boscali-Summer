using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Who belongs to the Fold and how its units show: cold cyan on the map, the game's own vehicle hidden, and one of the
/// <see cref="FoldShells"/> in its place. The vehicle underneath keeps its hit shapes, guns, sensors and AI.
/// </summary>
internal static class HellArmy
{
    private const float RecolourCooldown = 0.5f;

    // High-contrast cold Cherenkov cyan & surgical pale-gold tactical map ink (>=4.5:1 on dark tactical map).
    internal static readonly Color MapInk = new Color(0.49f, 0.83f, 0.99f, 1f);
    internal static readonly Color MapInkSelected = new Color(1.00f, 0.94f, 0.74f, 1f);

    private static readonly HashSet<Unit> Members = new HashSet<Unit>();
    private static readonly HashSet<Unit> Previews = new HashSet<Unit>();
    private static readonly Dictionary<Unit, UnitRig> Rigs = new Dictionary<Unit, UnitRig>(32);
    private static readonly List<Unit> Released = new List<Unit>(16);
    private static readonly List<Renderer> ScanScratch = new List<Renderer>(64);
    private static readonly List<Renderer> PartScanScratch = new List<Renderer>(32);

    private static float nextRefresh, nextRecolour = float.NegativeInfinity;

    internal static int HiddenStockUnits => Rigs.Count;

    internal static bool IsHell(Unit unit) =>
        unit != null && (HellSide.Side.Made || Previews.Count > 0) &&
        (HellSide.Side.Owns(unit.NetworkHQ) || (Previews.Count > 0 && Previews.Contains(unit)));

    internal static void Enlist(Unit unit)
    {
        if (unit == null) return;
        if (!HellSide.Side.Owns(unit.NetworkHQ)) Previews.Add(unit);
        else Previews.Remove(unit);
        bool added = Members.Add(unit);
        Dress(unit, attachShell: true);
        if (added) RecolourIcons();
    }

    /// <summary>Hides stock renderers on a monument donor (Void Heart anchor or Outer Void Spire) while keeping colliders/hitboxes intact.</summary>
    internal static void HideStockVisuals(Unit unit)
    {
        if (unit == null) return;
        if (!HellSide.Side.Owns(unit.NetworkHQ)) Previews.Add(unit);
        else Previews.Remove(unit);
        bool added = Members.Add(unit);
        Dress(unit, attachShell: false);
        if (added) RecolourIcons();
    }

    internal static void Frame(float now, float dt)
    {
        FoldShells.Frame(now, Mathf.Clamp(dt, 0f, 0.1f));
        if (now < nextRefresh) return;
        nextRefresh = now + 0.5f;

        Released.Clear();
        foreach (KeyValuePair<Unit, UnitRig> pair in Rigs)
        {
            Unit u = pair.Key;
            if (u == null || u.disabled || !IsHell(u))
                Released.Add(u);
        }
        for (int i = 0; i < Released.Count; i++)
        {
            Unit unit = Released[i];
            if (Rigs.TryGetValue(unit, out UnitRig rig))
            {
                rig.Dispose(restoreStock: unit != null && !unit.disabled);
                Rigs.Remove(unit);
            }
        }
        Released.Clear();

        bool changed = Members.RemoveWhere(unit => unit == null || unit.disabled || !IsHell(unit)) > 0;
        Previews.RemoveWhere(unit => unit == null);
        if (UnitRegistry.allUnits != null)
        {
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit unit = UnitRegistry.allUnits[i];
                if (unit == null || unit.disabled || !(unit is GroundVehicle || unit is Aircraft) || !HellSide.Side.Owns(unit.NetworkHQ))
                    continue;
                Previews.Remove(unit);
                changed |= Members.Add(unit);
                if (!Rigs.ContainsKey(unit)) Dress(unit, attachShell: true);
            }
        }

        if (changed) RecolourIcons();
    }

    private static void Dress(Unit unit, bool attachShell)
    {
        if (unit == null || unit.disabled || unit is Building || Rigs.ContainsKey(unit)) return;
        try
        {
            // Per-instance RCS floor on Rift Shard donors (never mutates shared AircraftDefinition).
            if (attachShell && unit is Aircraft ac && ac.RCS < 0.025f)
                ac.RCS = 0.025f;

            Rigs.Add(unit, new UnitRig(unit));
            if (attachShell) FoldShells.Attach(unit);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] Fold unit rig attach: " + e.Message);
        }
    }

    internal static void Clear()
    {
        FoldShells.Clear();
        bool hadAny = Rigs.Count > 0 || Members.Count > 0 || Previews.Count > 0;
        foreach (KeyValuePair<Unit, UnitRig> pair in Rigs)
            pair.Value?.Dispose(restoreStock: pair.Key != null);
        Rigs.Clear();
        Previews.Clear();
        Members.Clear();
        Released.Clear();
        nextRefresh = 0f;
        nextRecolour = float.NegativeInfinity;
        if (hadAny) RecolourIcons(force: true);
    }

    internal static void RecolourIcons(bool force = false)
    {
        float unscaled = Time.unscaledTime;
        if (!force && unscaled < nextRecolour) return;
        nextRecolour = unscaled + RecolourCooldown;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapIcons == null) return;
        for (int i = 0; i < map.mapIcons.Count; i++)
        {
            MapIcon icon = map.mapIcons[i];
            if (icon != null) icon.UpdateColor();
        }
    }

    /// <summary>Hides the game's own shape of a unit; its colliders, physics, guns and AI stay as they are.</summary>
    private sealed class UnitRig
    {
        private readonly List<(Renderer Renderer, bool OriginalForceOff)> hiddenStock = new List<(Renderer, bool)>(24);

        internal UnitRig(Unit unit) => ConcealStockRenderers(unit);

        private void ConcealStockRenderers(Unit unit)
        {
            ScanScratch.Clear();
            unit.GetComponentsInChildren(true, ScanScratch);
            Aircraft ac = unit as Aircraft;
            bool keepCockpit = ac != null && GameManager.GetLocalAircraft(out Aircraft localAc) && localAc == ac;
            Renderer[] cockpitRenderers = keepCockpit ? ac.cockpitRenderers : null;

            for (int i = 0; i < ScanScratch.Count; i++)
                TryHideStock(ScanScratch[i], cockpitRenderers, keepCockpit);

            if (unit.partLookup != null)
            {
                for (int i = 0; i < unit.partLookup.Count; i++)
                {
                    UnitPart part = unit.partLookup[i];
                    if (part == null || part.transform.IsChildOf(unit.transform)) continue;
                    PartScanScratch.Clear();
                    part.GetComponentsInChildren(true, PartScanScratch);
                    for (int j = 0; j < PartScanScratch.Count; j++)
                        TryHideStock(PartScanScratch[j], cockpitRenderers, keepCockpit);
                }
            }
            if (ac != null && !keepCockpit && ac.pilots != null)
            {
                for (int p = 0; p < ac.pilots.Length; p++)
                {
                    Pilot pilot = ac.pilots[p];
                    if (pilot == null) continue;
                    PartScanScratch.Clear();
                    pilot.GetComponentsInChildren(true, PartScanScratch);
                    for (int j = 0; j < PartScanScratch.Count; j++)
                        TryHideStock(PartScanScratch[j], null, keepCockpit: false);
                }
            }
            if (unit is GroundVehicle gv && gv.tracks != null)
                TryHideStock(gv.tracks, null, keepCockpit: false);

            ScanScratch.Clear();
            PartScanScratch.Clear();
        }

        private void TryHideStock(Renderer r, Renderer[] cockpitRenderers, bool keepCockpit)
        {
            if (r == null || !(r is MeshRenderer || r is SkinnedMeshRenderer)) return;
            int layer = r.gameObject.layer;
            if (layer == PhysicsLayers.Effects || layer == PhysicsLayers.HUD || layer == PhysicsLayers.UI) return;
            if (keepCockpit)
            {
                if (layer == PhysicsLayers.Cockpit) return;
                if (cockpitRenderers != null)
                {
                    for (int i = 0; i < cockpitRenderers.Length; i++)
                        if (cockpitRenderers[i] == r) return;
                }
                if (r.GetComponentInParent<Pilot>(true) != null) return;
            }
            for (int i = 0; i < hiddenStock.Count; i++)
                if (hiddenStock[i].Renderer == r) return;
            hiddenStock.Add((r, r.forceRenderingOff));
            r.forceRenderingOff = true;
        }

        internal void Dispose(bool restoreStock)
        {
            if (restoreStock)
                for (int i = 0; i < hiddenStock.Count; i++)
                    if (hiddenStock[i].Renderer != null) hiddenStock[i].Renderer.forceRenderingOff = hiddenStock[i].OriginalForceOff;
            hiddenStock.Clear();
        }
    }
}
