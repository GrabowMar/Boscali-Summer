using System;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Patches;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>The OPS part of a battle save: the FOBs and the OP banks. A save drops every FOB unit, so a load raises
/// them again. Saves are single player: a base or bank that is not the AI's is the local player's.</summary>
// shortcut: missions under way, waiting teams, the cyber trace, cooldowns, satellite orbits and damage to standing trucks are not saved; upgrade when a
// load has to resume an operation exactly.
internal sealed partial class OpsService
{
    internal JToken CaptureSave()
    {
        if (!GameAccess.IsServer() || !IsEnabled) return null;
        var bases = new JArray();
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            var modules = new JArray();
            for (int k = 0; k < b.Modules.Count; k++)
            {
                BaseModule m = b.Modules[k];
                // A paid truck still on the road counts as built.
                bool lost = m.State == ModuleLost || m.Truck == null || m.Truck.Unit == null || m.Truck.Unit.disabled;
                modules.Add(new JObject
                {
                    ["id"] = (int)m.Module, ["lost"] = lost, ["ring"] = m.Plot.Ring, ["flank"] = m.Plot.Side,
                    ["x"] = m.Plot.X, ["z"] = m.Plot.Z, ["yaw"] = m.Plot.Yaw,
                });
            }
            var dead = new JArray();
            for (int k = 0; k < b.Defenders.Count; k++)
            {
                BaseDefender d = b.Defenders[k];
                if (!d.Skipped && (d.Unit == null || d.Unit.disabled))
                    dead.Add(new JObject
                    {
                        ["slot"] = d.SlotId, ["kind"] = (int)d.Kind, ["module"] = (int)d.SourceModule,
                        ["x"] = d.PlacedX, ["z"] = d.PlacedZ,
                    });
            }
            bases.Add(new JObject
            {
                ["id"] = b.Id, ["side"] = b.Side, ["player"] = b.Owner != PlayerIdentity.None, ["name"] = b.OwnerName,
                ["x"] = b.X, ["z"] = b.Z, ["heading"] = b.Heading, ["seed"] = b.Seed, ["zone"] = b.ZoneId,
                ["breach"] = b.BreachedMask, ["modules"] = modules, ["dead"] = dead,
            });
        }
        var ledgers = new JArray();
        foreach (ServerOpLedger l in serverLedgers.Values)
        {
            // A sortie that has not fired yet is dropped: its OP goes back into the bank it came from.
            float pending = 0f;
            for (int i = 0; i < serverBases.Count; i++)
                for (int k = 0; k < serverBases[i].Modules.Count; k++)
                {
                    Sortie s = serverBases[i].Modules[k].Sortie;
                    if (s != null && serverBases[i].Side == l.Side && s.PendingOpOwner == l.Owner) pending += s.PendingOpCost;
                }
            ledgers.Add(new JObject { ["side"] = l.Side, ["player"] = l.Owner != PlayerIdentity.None, ["op"] = l.Balance + pending });
        }
        return new JObject
        {
            ["nextBase"] = nextBaseId, ["truck"] = truckSerial, ["defender"] = defenderSerial,
            ["bases"] = bases, ["ledgers"] = ledgers,
        };
    }

    internal void RestoreSave(JToken token)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !(token is JObject saved) || !(saved["bases"] is JArray bases)) return;
        // The AI may have founded a FOB while the battle loaded, with funds the save had already restored.
        for (int i = serverBases.Count - 1; i >= 0; i--) ScrapBase(serverBases[i]);
        serverLedgers.Clear();
        nextBaseId = Math.Max(nextBaseId, saved.Value<int?>("nextBase") ?? 1);
        truckSerial = Math.Max(truckSerial, saved.Value<int?>("truck") ?? 0);
        defenderSerial = Math.Max(defenderSerial, saved.Value<int?>("defender") ?? 0);

        ulong local = LocalOwner();
        bool own = false;
        foreach (JToken row in bases)
        {
            if (!(row is JObject item) || !(item["modules"] is JArray modules)) continue;
            int side = item.Value<int?>("side") ?? 0;
            if (side <= 0 || side > byte.MaxValue) continue;
            ulong owner = item.Value<bool?>("player") == true ? local : PlayerIdentity.None;
            var b = new ServerBase
            {
                Id = item.Value<int?>("id") ?? nextBaseId++, Side = (byte)side, Owner = owner,
                OwnerName = item.Value<string>("name") ?? "COMMAND",
                X = item.Value<float?>("x") ?? 0f, Z = item.Value<float?>("z") ?? 0f, Heading = item.Value<float?>("heading") ?? 0f,
                Seed = item.Value<int?>("seed") ?? 0, ZoneId = item.Value<int?>("zone") ?? 0,
                BreachedMask = (ushort)((item.Value<int?>("breach") ?? 0) & ((1 << OpsBaseLayout.WorkSlotCount) - 1)),
                Authority = ResolveAuthority(owner), Player = FindPlayer((byte)side, owner),
            };
            serverBases.Add(b);
            own |= owner != PlayerIdentity.None && side == WarState.LocalSide;
            foreach (JToken entry in modules)
            {
                if (!(entry is JObject mod)) continue;
                int id = mod.Value<int?>("id") ?? -1;
                if (id < 0 || id > byte.MaxValue || !OpsDoctrine.IsValid((byte)id) || FindModule(b, (OpsModule)id) != null) continue;
                var m = new BaseModule
                {
                    Module = (OpsModule)id, State = ModuleLost,
                    Plot = new OpsPlot((OpsModule)id, (sbyte)(mod.Value<int?>("ring") ?? 0), (sbyte)(mod.Value<int?>("flank") ?? 1),
                        mod.Value<float?>("x") ?? 0f, mod.Value<float?>("z") ?? 0f, mod.Value<float?>("yaw") ?? 0f),
                };
                b.Modules.Add(m);
                if (mod.Value<bool?>("lost") != true && !StandTruck(b, m))
                    logger?.LogWarning($"[Support.Ops] FOB #{b.Id} {OpsDoctrine.Def(m.Module).Name} could not be raised again");
            }
            if (item["dead"] is JArray dead)
                foreach (JToken entry in dead)
                    if (entry is JObject d)
                        b.Defenders.Add(new BaseDefender
                        {
                            SlotId = d.Value<int?>("slot") ?? 0, Kind = (OpsDefenseKind)(d.Value<int?>("kind") ?? 0),
                            SourceModule = (OpsModule)(d.Value<int?>("module") ?? 0),
                            PlacedX = d.Value<float?>("x") ?? 0f, PlacedZ = d.Value<float?>("z") ?? 0f,
                        });
            EnsureSites(b);
            // A module lost before the save is old news: its site comes back dead, or the next tick reports it destroyed.
            for (int k = 0; k < b.Sites.Length; k++)
                if (b.Sites[k] != null && FindModule(b, AnchorOf((WarOpsSiteKind)k)).State == ModuleLost)
                {
                    b.Sites[k].Record.Alive = false;
                    b.Sites[k].Record.Health01 = 0f;
                }
        }

        if (saved["ledgers"] is JArray ledgers)
            foreach (JToken row in ledgers)
            {
                if (!(row is JObject item)) continue;
                int side = item.Value<int?>("side") ?? 0;
                float op = item.Value<float?>("op") ?? -1f;
                if (side <= 0 || side > byte.MaxValue || !float.IsFinite(op) || op < 0f) continue;
                GetOrCreateLedger((byte)side, item.Value<bool?>("player") == true ? local : PlayerIdentity.None).Balance = op;
            }

        nextAiGrowAt = Time.unscaledTime + AiGrowEveryS;
        MarkDirtyAndSync();
        logger?.LogInfo($"[Support.Ops] Restored {serverBases.Count} FOBs. Missions under way, cooldowns and satellite orbits are not saved.");
        if (own) Notify(WarState.LocalSide, HudTone.Info, "Your FOB is back. Missions under way and cooldowns were not saved");
    }

    /// <summary>A module of a restored base: its truck stands on the pad at once, with no drive and no charge.</summary>
    private bool StandTruck(ServerBase b, BaseModule m)
    {
        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(m.Module);
        FactionHQ hq = FindHqForSide(b.Side);
        VehicleDefinition vdef = FindVehicleDef(def.TruckKeys, VehicleType.TRUCK);
        if (hq == null || vdef == null || vdef.unitPrefab == null || Spawner.i == null) return false;
        OpsBaseLayout.TruckSpot(m.Plot, out float sx, out float sz, out float syaw);
        GlobalPosition spot = World(b, sx, sz);
        GroundVehicle truck = Spawner.i.SpawnVehicle(vdef.unitPrefab, OnWheels(spot, vdef), Quaternion.Euler(0f, b.Heading + syaw, 0f),
            Vector3.zero, hq, TruckUniquePrefix + b.Side + "_" + b.Id + "_" + (int)m.Module + "_" + (++truckSerial), 1f, true, b.Player);
        if (truck == null) return false;
        TakeOrders(truck);
        OpsTruckDrivePatch.Register(truck);
        m.Truck = new BaseTruck { Unit = truck, Def = vdef, Route = new[] { spot }, Parked = true, QueueIndex = b.NextQueueIndex++ };
        m.State = ModuleStanding;
        return true;
    }

    /// <summary>Takes a base off the map and gives an AI side back what it paid for it. A player's money needs no
    /// refund: the save restores their allocation after this.</summary>
    private void ScrapBase(ServerBase b)
    {
        float paid = OpsEconomy.FoundCost;
        for (int i = 0; i < b.Modules.Count; i++)
            if (b.Modules[i].Module != OpsModule.CommandPost) paid += OpsEconomy.ModuleCostM(b.Modules[i].Module);
        FactionHQ hq = b.Owner == PlayerIdentity.None && !IsBypassActive ? FindHqForSide(b.Side) : null;
        if (hq != null) hq.AddFunds(paid);

        for (int kind = 0; kind < b.Sites.Length; kind++)
            if (b.Sites[kind] != null) RetireSite(b, kind);
        for (int i = 0; i < b.Modules.Count; i++) Despawn(b.Modules[i]);
        DespawnAllDefenders(b);
        serverBases.Remove(b);
    }
}
