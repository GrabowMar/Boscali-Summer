using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Who holds which ground, as each faction sees it: by the towns of a war, or by the airbases without one. Worked out again only
/// when one of them changes hands or is being taken.
/// </summary>
internal sealed class TerritoryControlView : ISceneService, TheaterState.ITerritoryHandler
{
    private const int MostViewers = 8, MostTowns = 256;
    private const float LookS = 1f;

    private sealed class Viewer
    {
        internal ControlZones Zones;
        internal float Looked = -1f;
    }

    internal static TerritoryControlView Active { get; private set; }

    private readonly Dictionary<FactionHQ, Viewer> viewers = new Dictionary<FactionHQ, Viewer>();
    private readonly List<ControlTown> towns = new List<ControlTown>(64);
    private ControlTiles tiles;

    /// <summary>Zone-indexed hex tiles shared with <see cref="BoscaliSummer.Core.Ai.Strategic.SectorBorders"/>.</summary>
    internal ControlTiles CurrentTiles => tiles;

    internal void Bind() => Active = this;

    internal void Unbind()
    {
        ResetForScene();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public ControlZones Read(FactionHQ hq)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        var map = level != null ? level.LoadedMapSettings : null;
        if (hq == null || map == null) return null;
        if (!viewers.TryGetValue(hq, out Viewer viewer))
        {
            if (viewers.Count >= MostViewers) return null;
            viewers.Add(hq, viewer = new Viewer());
        }
        float now = Time.timeSinceLevelLoad;
        if (viewer.Looked >= 0f && now >= viewer.Looked && now - viewer.Looked < LookS) return viewer.Zones;
        viewer.Looked = now;

        ReadTowns(hq);
        ControlTown[] seen = null;
        if (tiles == null || !tiles.Charted || !tiles.IsFor(towns))
        {
            // The coast is known as soon as the map on screen has loaded. A dedicated server has none, so there all of it is land.
            CommandOverlayState.MapProjection.TryGetIsLand(out Func<float, float, bool> isLand);
            if (tiles == null || isLand != null || !tiles.IsFor(towns))
                tiles = new ControlTiles(map.MapSize.x, map.MapSize.y, seen = towns.ToArray(), isLand);
        }
        if (viewer.Zones == null || !viewer.Zones.Shows(tiles, towns)) viewer.Zones = new ControlZones(tiles, seen ?? towns.ToArray());
        return viewer.Zones;
    }

    private void ReadTowns(FactionHQ hq)
    {
        towns.Clear();
        WarSnapshotView war = WarState.Available ? WarState.Snapshot : WarSnapshotView.Empty;
        if (war.Zones.Count > 0)
        {
            byte side = ResolveSide(hq);
            for (int i = 0; i < war.Zones.Count && towns.Count < MostTowns; i++)
            {
                WarZoneView zone = war.Zones[i];
                towns.Add(new ControlTown
                {
                    X = zone.X, Z = zone.Z, Holder = As(zone.Owner, side), Taker = As(zone.CandidateOwner, side),
                    Taken = Mathf.Clamp01(zone.CaptureHoldSeconds / WarRules.CaptureHoldSecondsThreshold)
                });
            }
            return;
        }
        if (FactionRegistry.airbaseLookup == null) return;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (towns.Count >= MostTowns) break;
            if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
            FactionHQ owner = airbase.CurrentHQ;
            bool peace = owner != null && owner != hq && FactionPeace.Any && hq.faction != null && owner.faction != null &&
                FactionPeace.Between(hq.faction.factionName, owner.faction.factionName);
            Vector3 at = (airbase.center != null ? airbase.center : airbase.transform).GlobalPosition().AsVector3();
            towns.Add(new ControlTown { X = at.x, Z = at.z, Holder = (sbyte)(owner == null || peace ? 0 : owner == hq ? 1 : -1) });
        }
    }

    private static sbyte As(byte owner, byte side) => (sbyte)(owner == 0 ? 0 : owner == side ? 1 : -1);

    private static byte ResolveSide(FactionHQ hq)
    {
        if (hq == null) return 0;
        byte side = FactionSideMap.SideOf(hq);
        if (side != 0) return side;
        return GameAccess.TryGetLocalFaction(out FactionHQ localHq) && hq == localHq ? WarState.LocalSide : (byte)0;
    }

    public bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z)
    {
        x = z = 0f;
        ControlZones zones = ReadFaction(factionId);
        return zones != null && zones.TryNearestEdge(playerX, playerZ, out x, out z);
    }

    public bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
    {
        ControlZones zones = ReadFaction(factionId);
        hold = zones != null ? zones.HoldAt(x, z) : 0f;
        return zones != null && zones.Tiles.At(x, z) >= 0;
    }

    private ControlZones ReadFaction(int factionId)
    {
        int count = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (++count > MostViewers) break;
            if (hq != null && hq.GetInstanceID() == factionId) return Read(hq);
        }
        return null;
    }

    public void ResetForScene()
    {
        viewers.Clear();
        tiles = null;
        TheaterFrame.Invalidate();
    }
}
