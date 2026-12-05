using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class UplinkSpawner
    {
        private const int MaximumOwned = 8 * 24;
        private readonly List<Unit> owned = new List<Unit>(MaximumOwned);
        private readonly List<Unit> pendingCleanup = new List<Unit>(MaximumOwned);

        private sealed class PadGroup
        {
            public readonly List<Unit> Units = new List<Unit>();
            public readonly Building[] Bays = new Building[SpaceProgression.MaxLaunchBays];
            public readonly GlobalPosition[] Origins = new GlobalPosition[SpaceProgression.MaxLaunchBays];
            public Airbase Fob;
        }

        private readonly struct SiteItem
        {
            public readonly string Key;
            public readonly Vector3 Offset;
            public readonly bool Building;
            public readonly int Bay;
            public readonly bool AtFob;

            public SiteItem(string key, float x, float z, bool building = false, int bay = -1, bool atFob = false)
            {
                Key = key; Offset = new Vector3(x, 0f, z); Building = building; Bay = bay; AtFob = atFob;
            }
        }

        private static readonly SiteItem[] Basic =
        {
            new SiteItem("gabionBunker1", 0f, 0f, building: true, bay: 0),
            new SiteItem("SPAAG1", 36f, 0f)
        };
        private static readonly SiteItem[] Defended =
        {
            new SiteItem("RadarSAM1", -42f, -24f),
            new SiteItem("RadarContainer1", 24f, -30f),
            new SiteItem("SPAAG1", -40f, 34f)
        };
        private static readonly SiteItem[] ComplexExtras =
        {
            new SiteItem("gabionBunker1", 64f, 0f, building: true, bay: 1),
            new SiteItem("RadarSAM1", 113f, -24f),
            new SiteItem("SPAAG1", 112f, 36f),
            new SiteItem("Emplacement1_MANPADS", -23f, 61f, building: true),
            new SiteItem("Emplacement1_MANPADS", 95f, 61f, building: true),
            new SiteItem("Helipad", 10f, 146f, building: true, atFob: true),
            new SiteItem("Helipad", 54f, 146f, building: true, atFob: true),
            new SiteItem("controlTower1", 32f, 110f, building: true, atFob: true),
            new SiteItem("gabionBunker1", -7f, 111f, building: true, atFob: true),
            new SiteItem("gabionBunker1", 71f, 111f, building: true, atFob: true),
            new SiteItem("fuelTank1", -26f, 147f, building: true, atFob: true),
            new SiteItem("ammunitionBunker", 94f, 149f, building: true, atFob: true)
        };
        private static readonly SiteItem[][] Layouts =
        {
            Basic, Combine(Basic, Defended), Combine(Combine(Basic, Defended), ComplexExtras)
        };
        private readonly Dictionary<Unit, PadGroup> groups = new Dictionary<Unit, PadGroup>();
        // Site vehicle -> its health when spawned (the pad baseline the rod cap is measured against).
        private readonly Dictionary<Unit, float> baselines = new Dictionary<Unit, float>();
        private int serial;

        internal bool Owns(Unit unit)
        {
            if (unit == null) return false;
            if (owned.Contains(unit)) return true;
            foreach (PadGroup group in groups.Values) if (group.Units.Contains(unit)) return true;
            return false;
        }

        internal bool TryPadBaseline(Unit unit, out float baseline)
        {
            baseline = 0f;
            return !ReferenceEquals(unit, null) && baselines.TryGetValue(unit, out baseline) && baseline > 0f;
        }

        internal void DiscardGroup(Unit site)
        {
            if (ReferenceEquals(site, null) || !groups.TryGetValue(site, out PadGroup group)) return;
            groups.Remove(site);
            RemoveGroup(group);
        }

        private void RemoveGroup(PadGroup group)
        {
            foreach (Building bay in group.Bays)
                if (!ReferenceEquals(bay, null)) baselines.Remove(bay);
            for (int i = group.Units.Count - 1; i >= 0; i--) Remove(group.Units[i]);
            SpaceHeliFob.Remove(group.Fob);
        }

        internal int OperableBays(Unit site, FactionHQ owner, int count, bool captured, out float health, out Unit link)
        {
            health = 0f;
            link = null;
            if (ReferenceEquals(site, null) || !groups.TryGetValue(site, out PadGroup group)) return 0;
            int mask = 0;
            for (int bay = 0; bay < count; bay++)
            {
                Building structure = group.Bays[bay];
                if (Down(structure, owner) || !TryPadBaseline(structure, out float baseline)) continue;
                if (link == null) link = structure;
                mask |= 1 << bay;
                health += Mathf.Clamp01(Health(structure) / baseline);
            }
            health /= count;
            bool fobDown = mask == 0 || captured;
            if (group.Fob != null && group.Fob.disabled != fobDown) group.Fob.SetDisabled(fobDown);
            return mask;
        }

        internal bool TryLaunchOrigin(Unit site, int bay, out GlobalPosition origin)
        {
            origin = default;
            if (ReferenceEquals(site, null) || !groups.TryGetValue(site, out PadGroup group) ||
                group.Bays[bay] == null) return false;
            origin = group.Origins[bay];
            return true;
        }

        internal bool IsFob(Airbase airbase) => airbase != null &&
            airbase.SavedAirbase.UniqueName.StartsWith(SpaceHeliFob.Prefix, StringComparison.Ordinal);

        private static SiteItem[] Combine(SiteItem[] first, SiteItem[] second)
        {
            var combined = new SiteItem[first.Length + second.Length];
            first.CopyTo(combined, 0);
            second.CopyTo(combined, first.Length);
            return combined;
        }

        internal bool CanPlace(int pad, GlobalPosition anchor, Airbase parent, int tier = 1) =>
            TryPlan(Math.Clamp(tier, 1, SpaceProgression.MaxPadTier) - 1, anchor, parent, out _, out _, out _, out _, out _);

        private static bool TryPlan(int layoutIndex, GlobalPosition anchor, Airbase parent, out SiteItem[] layout,
            out UnitDefinition[] definitions, out GlobalPosition[] positions, out GlobalPosition[] origins, out GlobalPosition fob)
        {
            int tier = Math.Clamp(layoutIndex + 1, 1, SpaceProgression.MaxPadTier);
            layout = Layouts[tier - 1];
            definitions = new UnitDefinition[layout.Length];
            positions = new GlobalPosition[layout.Length];
            origins = new GlobalPosition[SpaceProgression.LaunchBaysForTier(tier)];
            fob = default;
            Vector3 center = anchor.ToLocalPosition();
            for (int i = 0; i < layout.Length; i++)
            {
                SiteItem item = layout[i];
                UnitDefinition definition = item.Building ? FindBuilding(item.Key) : Find(item.Key);
                if (definition == null && item.Key == "RadarContainer1") definition = Find("RadarSAM1");
                Vector3 desired = center + item.Offset;
                if (!Legal(desired, parent) || !TryPlace(definition, desired, out Vector3 point) || !Legal(point, parent)) return false;
                definitions[i] = definition;
                positions[i] = point.ToGlobalPosition();
                if (item.Bay < 0) continue;
                Vector3 deck = point + LaunchPadArt.DeckOffset;
                if (!TryFootprint(deck, new Vector3(8f, 1f, 8f), out Vector3 ground)) return false;
                origins[item.Bay] = (ground + Vector3.up * LaunchPadArt.DeckHeight).ToGlobalPosition();
            }
            if (SpaceProgression.LaunchBaysForTier(tier) == 1) return true;
            Vector3 fobCenter = center + new Vector3(32f, 0f, 146f);
            if (!GroundPlacement.DryGround(fobCenter, out Vector3 fobGround)) return false;
            fob = fobGround.ToGlobalPosition();
            return true;
        }

        private static bool TryPlace(UnitDefinition definition, Vector3 desired, out Vector3 point)
        {
            point = default;
            if (definition is not BuildingDefinition) return GroundPlacement.TryPlace(definition, desired, Quaternion.identity, out point);
            Vector3 offset = definition.spawnOffset;
            Vector3 half = new Vector3(Mathf.Max(3f, definition.width * 0.5f), Mathf.Max(0.5f, definition.height * 0.5f),
                Mathf.Max(3f, definition.length * 0.5f));
            if (!TryFootprint(desired + new Vector3(offset.x, 0f, offset.z), half, out Vector3 ground)) return false;
            point = ground + Vector3.up * offset.y;
            return true;
        }

        private static bool TryFootprint(Vector3 desired, Vector3 half, out Vector3 ground)
        {
            if (!GroundPlacement.DryGround(desired, out ground)) return false;
            for (int corner = 0; corner < 4; corner++)
            {
                Vector3 probe = ground + new Vector3((corner & 1) == 0 ? -half.x : half.x, 0f, (corner & 2) == 0 ? -half.z : half.z);
                if (!GroundPlacement.DryGround(probe, out Vector3 sample) || Mathf.Abs(sample.y - ground.y) > 1f) return false;
            }
            return !Physics.CheckBox(ground + Vector3.up * (half.y + 0.2f), half, Quaternion.identity,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        public bool TryCreate(FactionHQ owner, int pad, GlobalPosition anchor, Airbase parent, out Unit uplink, int tier = 1)
        {
            uplink = null;
            tier = Math.Clamp(tier, 1, SpaceProgression.MaxPadTier);
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (owner == null || spawner == null || !spawner.IsServer || owned.Count > MaximumOwned - Layouts[tier - 1].Length ||
                (parent != null && (parent.disabled || parent.CurrentHQ != owner)) ||
                !TryPlan(tier - 1, anchor, parent, out SiteItem[] layout, out UnitDefinition[] definitions,
                    out GlobalPosition[] positions, out GlobalPosition[] origins, out GlobalPosition fob)) return false;
            var group = new PadGroup();
            try
            {
                if (SpaceProgression.LaunchBaysForTier(tier) > 1)
                {
                    int firstHelipad = Array.FindIndex(layout, item => item.Key == "Helipad");
                    group.Fob = SpaceHeliFob.Create(spawner, owner, fob, positions[firstHelipad], positions[firstHelipad + 1], ++serial);
                }
                for (int i = 0; i < definitions.Length; i++)
                {
                    SiteItem item = layout[i];
                    string prefix = item.Bay >= 0 ? LaunchPadArt.PadPrefix : SupportNaming.Prefix + "UplinkGuard:";
                    string name = prefix + owner.name + ":" + pad + ":" + (++serial);
                    Unit unit = item.Building
                        ? spawner.SpawnBuilding(definitions[i].unitPrefab, positions[i], Quaternion.identity, owner,
                            item.AtFob ? group.Fob : null, name, false, null)
                        : spawner.SpawnVehicle(definitions[i].unitPrefab, positions[i], Quaternion.identity, Vector3.zero, owner, name, 1f, true, null);
                    if (unit == null) throw new InvalidOperationException("Native uplink group spawn refused");
                    owned.Add(unit);
                    group.Units.Add(unit);
                    if (!unit.IsServer || unit.NetworkHQ != owner || unit.disabled || Health(unit) <= 0f)
                        throw new InvalidOperationException("Native uplink group is not operational");
                    if (item.AtFob) group.Fob.AddBuilding((Building)unit, errorIfAlreadyMember: false);
                    if (unit is GroundVehicle vehicle) vehicle.SetHoldPosition(true);
                    if (item.Bay < 0) continue;
                    group.Bays[item.Bay] = (Building)unit;
                    group.Origins[item.Bay] = origins[item.Bay];
                    baselines[unit] = Health(unit);
                    LaunchPadArt.Attach(group.Bays[item.Bay]);
                    if (item.Bay == 0) uplink = unit;
                }
                groups[uplink] = group;
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("[Support.Space] Site placement refused: " + e.Message);
                RemoveGroup(group);
                uplink = null;
                return false;
            }
        }

        internal bool TryUpgrade(FactionHQ owner, Unit site, int pad, int newTier, Airbase parent)
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (owner == null || spawner == null || !spawner.IsServer || ReferenceEquals(site, null) ||
                !groups.TryGetValue(site, out PadGroup group)) return false;
            newTier = Math.Clamp(newTier, 2, SpaceProgression.MaxPadTier);
            SiteItem[] extras = newTier == 2 ? Defended : ComplexExtras;
            Vector3 anchor = site.transform.position;
            if (newTier >= SpaceProgression.MaxPadTier && group.Fob == null)
            {
                Vector3 heli1Desired = anchor + new Vector3(10f, 0f, 146f);
                Vector3 heli2Desired = anchor + new Vector3(54f, 0f, 146f);
                Vector3 fobDesired = anchor + new Vector3(32f, 0f, 146f);
                if (GroundPlacement.DryGround(fobDesired, out Vector3 fg) &&
                    GroundPlacement.DryGround(heli1Desired, out Vector3 h1) &&
                    GroundPlacement.DryGround(heli2Desired, out Vector3 h2))
                {
                    group.Fob = SpaceHeliFob.Create(spawner, owner, fg.ToGlobalPosition(), h1.ToGlobalPosition(), h2.ToGlobalPosition(), ++serial);
                }
            }
            for (int i = 0; i < extras.Length && owned.Count < MaximumOwned; i++)
            {
                SiteItem item = extras[i];
                if (item.AtFob && group.Fob == null) continue;
                UnitDefinition definition = item.Building ? FindBuilding(item.Key) : Find(item.Key);
                if (definition == null && item.Key == "RadarContainer1") definition = Find("RadarSAM1");
                if (definition == null) continue;
                Vector3 desired = anchor + item.Offset;
                if (!TryPlace(definition, desired, out Vector3 point)) continue;
                string prefix = item.Bay >= 0 ? LaunchPadArt.PadPrefix : SupportNaming.Prefix + "UplinkGuard:";
                string name = prefix + owner.name + ":" + pad + ":" + (++serial);
                try
                {
                    Unit unit = item.Building
                        ? spawner.SpawnBuilding(definition.unitPrefab, point.ToGlobalPosition(), Quaternion.identity, owner,
                            item.AtFob ? group.Fob : null, name, false, null)
                        : spawner.SpawnVehicle(definition.unitPrefab, point.ToGlobalPosition(), Quaternion.identity, Vector3.zero, owner, name, 1f, true, null);
                    if (unit == null) continue;
                    owned.Add(unit);
                    group.Units.Add(unit);
                    if (item.AtFob && group.Fob != null) group.Fob.AddBuilding((Building)unit, errorIfAlreadyMember: false);
                    if (unit is GroundVehicle vehicle) vehicle.SetHoldPosition(true);
                    if (item.Bay >= 0 && item.Bay < SpaceProgression.MaxLaunchBays)
                    {
                        group.Bays[item.Bay] = (Building)unit;
                        Vector3 deck = point + LaunchPadArt.DeckOffset;
                        Vector3 ground = GroundPlacement.DryGround(deck, out Vector3 dg) ? dg : point;
                        group.Origins[item.Bay] = (ground + Vector3.up * LaunchPadArt.DeckHeight).ToGlobalPosition();
                        baselines[unit] = Health(unit);
                        LaunchPadArt.Attach(group.Bays[item.Bay]);
                    }
                }
                catch (Exception e) { Plugin.Logger?.LogDebug("[Support.Space] Upgrade extra skipped: " + e.Message); }
            }
            return true;
        }

        public void ResetForScene()
        {
            foreach (PadGroup group in groups.Values) RemoveGroup(group);
            for (int i = owned.Count - 1; i >= 0; i--) Remove(owned[i]);
            groups.Clear();
            baselines.Clear();
        }

        internal void RetryCleanup()
        {
            for (int i = pendingCleanup.Count - 1; i >= 0; i--) Remove(pendingCleanup[i]);
        }

        private void Remove(Unit unit)
        {
            try
            {
                if (unit != null)
                {
                    Spawner spawner = NetworkSceneSingleton<Spawner>.i;
                    try
                    {
                        unit.Networkdisabled = true;
                        unit.gameObject.SetActive(false);
                        if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                            spawner.ServerObjectManager.Destroy(unit.gameObject);
                    }
                    finally
                    {
                        if (unit != null) UnityEngine.Object.Destroy(unit.gameObject);
                    }
                }
                for (int i = owned.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(owned[i], unit)) { owned.RemoveAt(i); break; }
                for (int i = pendingCleanup.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(pendingCleanup[i], unit)) { pendingCleanup.RemoveAt(i); break; }
            }
            catch (Exception e)
            {
                Retry(unit);
                Plugin.Logger?.LogWarning("[Support.Space] Native site cleanup will retry: " + e.Message);
            }
        }

        private void Retry(Unit unit)
        {
            if (!pendingCleanup.Contains(unit) && pendingCleanup.Count < MaximumOwned) pendingCleanup.Add(unit);
        }

        internal static float Health(Unit unit)
        {
            if (unit == null) return 0f;
            List<UnitPart> parts = unit.GetAllParts();
            if (parts == null || parts.Count == 0 || parts.Count > 256) return 0f;
            float total = 0f;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && !parts[i].IsDetached() && float.IsFinite(parts[i].hitPoints))
                    total += Mathf.Max(0f, parts[i].hitPoints);
            return float.IsFinite(total) ? total : 0f;
        }

        /// <summary>
        /// Rod-hardened pads: one rod hit takes at most RodPadShare of the pad's baseline from <paramref name="unit"/>; under STARFALL
        /// (<paramref name="floor"/>) it never takes the pad below RodPadFloor. Pure arithmetic on the unit's current health.
        /// </summary>
        internal static float RodDamageCap(Unit unit, float damage, float baseline, bool floor = false)
        {
            if (unit == null || !float.IsFinite(damage) || damage <= 0f || !float.IsFinite(baseline) || baseline <= 0f) return damage;
            float cap = Domain.Space.SpaceProgression.RodPadShare * baseline;
            if (floor) cap = Mathf.Min(cap, Mathf.Max(0f, Health(unit) - Domain.Space.SpaceProgression.RodPadFloor * baseline));
            return Mathf.Min(damage, cap);
        }

        internal static bool Down(Unit unit, FactionHQ owner)
        {
            if (unit == null || unit.disabled || unit.NetworkHQ != owner) return true;
            List<UnitPart> parts = unit.GetAllParts();
            if (parts == null || parts.Count == 0 || parts.Count > 256) return true;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && parts[i].criticalPart &&
                    (parts[i].IsDetached() || parts[i].hitPoints <= 0f)) return true;
            return Health(unit) <= 0f;
        }

        private static BuildingDefinition FindBuilding(string key)
        {
            var definitions = Encyclopedia.i != null ? Encyclopedia.i.buildings : null;
            if (definitions == null) return null;
            foreach (BuildingDefinition definition in definitions)
                if (definition != null && definition.jsonKey == key && definition.unitPrefab != null &&
                    definition.unitPrefab.GetComponent<Building>() != null && definition.IsAllowed(MissionManager.AllowEventContent))
                    return definition;
            return null;
        }

        internal static VehicleDefinition Find(string key)
        {
            List<VehicleDefinition> definitions = Encyclopedia.i != null ? Encyclopedia.i.vehicles : null;
            if (definitions == null) return null;
            if (definitions.Count > 256) return null;
            for (int i = 0; i < definitions.Count && i < 256; i++)
            {
                VehicleDefinition definition = definitions[i];
                if (definition != null && definition.jsonKey == key && GroundPlacement.Usable(definition) &&
                    definition.unitPrefab.GetComponent<GroundVehicle>() != null) return definition;
            }
            return null;
        }

        internal static bool Legal(Vector3 local, Airbase parent)
        {
            Vector2 span = TheaterFrame.Resolve();
            GlobalPosition global = local.ToGlobalPosition();
            float diagonal = span.magnitude;
            float exclusion = Mathf.Clamp(500f * Mathf.Clamp(diagonal / 150000f, 0.4f, 2.5f), 250f, 1000f);
            // Carriers are Airbase objects too; a pad is never on a ship.
            if ((parent != null && parent.AttachedAirbase) || !float.IsFinite(local.x) || !float.IsFinite(local.y) || !float.IsFinite(local.z) ||
                Math.Abs(global.x) > span.x * 0.5f - exclusion || Math.Abs(global.z) > span.y * 0.5f - exclusion) return false;
            if (FactionRegistry.airbaseLookup != null)
            {
                if (FactionRegistry.airbaseLookup.Count > 128) return false;
                int examined = 0;
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (++examined > 128) return false;
                    if (airbase == null || airbase.center == null || airbase.AttachedAirbase) continue;
                    float radius = airbase.GetRadius() + exclusion;
                    if (HorizontalSquared(local, airbase.center.position) < radius * radius) return false;
                    if (airbase.runways == null) continue;
                    if (airbase.runways.Length > 32) return false;
                    for (int i = 0; i < airbase.runways.Length && i < 32; i++)
                    {
                        Airbase.Runway runway = airbase.runways[i];
                        if (runway?.Start == null || runway.End == null) continue;
                        Vector3 a = runway.Start.position, b = runway.End.position;
                        Vector3 delta = b - a; delta.y = 0f;
                        float t = delta.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(local - a, delta) / delta.sqrMagnitude) : 0f;
                        float clearance = runway.GetWidth() * 0.5f + exclusion;
                        if (HorizontalSquared(local, a + delta * t) < clearance * clearance) return false;
                    }
                }
            }

            List<Unit> units = UnitRegistry.allUnits;
            if (units != null)
                for (int i = 0; i < units.Count && i < 4096; i++)
                    if (units[i] is Aircraft aircraft && HorizontalSquared(local, aircraft.startPosition.ToLocalPosition()) < exclusion * exclusion)
                        return false;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs != null)
            {
                if (hqs.Count > 8) return false;
                foreach (FactionHQ hq in hqs)
                {
                    if (hq == null) continue;
                    var zones = hq.GetExclusionZones();
                    if (zones == null) continue;
                    if (zones.Count > 128) return false;
                    for (int i = 0; i < zones.Count && i < 128; i++)
                        if (HorizontalSquared(local, zones[i].position.ToLocalPosition()) < zones[i].radius * zones[i].radius) return false;
                }
            }
            return true;
        }

        private static float HorizontalSquared(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return x * x + z * z;
        }
    }
}
