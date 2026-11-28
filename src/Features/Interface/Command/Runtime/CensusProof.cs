using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Territory;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Runtime
{
#if !PUBLIC_RELEASE

    public static class CensusProof
    {
        private static bool InSimRun => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("CensusProof", "Read", "requires a nomodkit scenario run");
            if (!ModuleServices.TryGet(out ITheaterCensusSource command)) return Failure("CensusProof", "Read", "the theater census is not running");
            if (!GameAccess.TryFindFaction(Text(args, "faction"), out FactionHQ hq)) return Failure("CensusProof", "Read", "no such faction");

            command.TryGetLatest(out TheaterCensus applied, out float appliedAt);
            bool measured = command.TryMeasure(hq, out TheaterCensus fresh);
            TacticalSectorGrid grid = ModuleServices.TryGet(out ITerritoryIngress ingress) ? ingress.Read(hq) : null;
            int gridBases = -1, contactCells = -1, contestedWithoutContact = -1;
            if (grid != null)
            {
                CountContact(grid, out contactCells, out contestedWithoutContact);
                gridBases = 0;
                foreach (TacticalSectorGrid.TacticalNode node in grid.GetNodes())
                    if (node.IsAirbase && node.IsContested && node.Faction == SectorControl.Friendly) gridBases++;
            }

            var state = new TacticalTheaterState();
            CensusBag.Apply(state, applied);
            float now = Time.unscaledTime;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "t", Time.timeSinceLevelLoad },
                { "census", Describe(applied, appliedAt >= 0f ? now - appliedAt : -1f) },
                { "fresh", Describe(fresh, measured ? 0f : -1f) },
                {
                    "ticker", new Dictionary<string, object>
                    {
                        { "level", state.DefconLevel }, { "territory", Finite(state.TerritoryControlRatio) }, { "airRatio", Finite(state.AirSuperiorityRatio) },
                        { "clashes", state.ActiveClashesCount }, { "contestedBases", state.ContestedAirbaseCount }, { "warning", state.ActiveThreatWarning ?? "" },
                    }
                },
                {
                    "grid", new Dictionary<string, object>
                    {
                        { "available", grid != null ? 1 : 0 },
                        { "sectorsContested", grid != null ? grid.ContestedSectorCount : -1 }, { "sectorsFriendly", grid != null ? grid.FriendlySectorCount : -1 },
                        { "sectorsHostile", grid != null ? grid.HostileSectorCount : -1 }, { "sectorsNeutral", grid != null ? grid.NeutralSectorCount : -1 },
                        { "cells", grid != null ? grid.TotalSectors : -1 }, { "contestedBases", gridBases }, { "contactCells", contactCells },
                    }
                },
                {
                    "check", new Dictionary<string, object>
                    {
                        { "contestedBasesDelta", measured && gridBases >= 0 && fresh.BasesContested >= 0 ? Math.Abs(fresh.BasesContested - gridBases) : -1 },
                        { "sectorsDelta", measured && grid != null && fresh.SectorsContested >= 0 ? Math.Abs(fresh.SectorsContested - grid.ContestedSectorCount) : -1 },

                        { "contestedWithoutContact", contestedWithoutContact },

                        { "tickerLevelDelta", appliedAt >= 0f ? Math.Abs(state.DefconLevel - applied.Threat) : -1 },
                    }
                },
            };
        }

        private static void CountContact(TacticalSectorGrid grid, out int contact, out int contestedWithoutContact)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var friendly = (float[])typeof(TacticalSectorGrid).GetField("friendlyForce", flags)?.GetValue(grid);
            var hostile = (float[])typeof(TacticalSectorGrid).GetField("hostileForce", flags)?.GetValue(grid);
            var anchors = (byte[])typeof(TacticalSectorGrid).GetField("nodeAnchors", flags)?.GetValue(grid);
            var states = (SectorControl[])typeof(TacticalSectorGrid).GetField("sectorStates", flags)?.GetValue(grid);
            contact = contestedWithoutContact = -1;
            if (friendly == null || hostile == null || anchors == null || states == null) return;
            contact = contestedWithoutContact = 0;
            for (int i = 0; i < grid.TotalSectors; i++)
            {
                bool touching = friendly[i] > ControlFieldCore.PresenceThreshold && hostile[i] > ControlFieldCore.PresenceThreshold;
                if (touching) contact++;
                if (states[i] == SectorControl.Contested && !touching && anchors[i] != 3) contestedWithoutContact++;
            }
        }

        private static Dictionary<string, object> Describe(in TheaterCensus c, float appliedAgo) => new Dictionary<string, object>
        {
            { "known", c.Known ? 1 : 0 }, { "appliedAgo", appliedAgo },
            { "airFriendly", c.AirFriendly }, { "airParked", c.AirParked }, { "airHostileTracked", c.AirHostileTracked },
            { "groundFriendly", c.GroundFriendly }, { "groundHostileTracked", c.GroundHostileTracked },
            { "shipsFriendly", c.ShipsFriendly }, { "shipsHostileTracked", c.ShipsHostileTracked },
            { "basesFriendly", c.BasesFriendly }, { "basesHostile", c.BasesHostile }, { "basesNeutral", c.BasesNeutral }, { "basesContested", c.BasesContested },
            { "radars", c.Radars },
            { "sectorsFriendly", c.SectorsFriendly }, { "sectorsHostile", c.SectorsHostile }, { "sectorsContested", c.SectorsContested }, { "sectorsNeutral", c.SectorsNeutral },
            { "sortieCap", c.SortieCap }, { "sortieSead", c.SortieSead }, { "sortieCas", c.SortieCas }, { "sortieStrike", c.SortieStrike }, { "sortieTransit", c.SortieTransit },
            { "frontMetres", c.FrontMetres }, { "threat", (int)c.Threat }, { "threatWhy", c.ThreatWhy.ToString() },
        };

        private static float Finite(float value) => !float.IsFinite(value) ? -1f : value;
    }
#endif
}
