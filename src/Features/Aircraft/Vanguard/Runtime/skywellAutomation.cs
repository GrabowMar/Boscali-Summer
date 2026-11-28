#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    public static partial class VanguardAutomation
    {
        private static Aircraft Rx(Dictionary<string, object> args) => Has(args, "rx") ? Arg(args, "rxUnit") as Aircraft : receiver;

        private static Dictionary<string, object> SkywellBind(Dictionary<string, object> args)
        {
            Aircraft candidate = Arg(args, "idUnit") as Aircraft;
            if (candidate == null || candidate.disabled || SkywellBoard.KitStation(candidate) == null)
                return Failure("VanguardAutomation", "skybind", "the registered tanker must already carry SKYWELL");
            tanker = candidate;
            receiver = Arg(args, "rxUnit") as Aircraft;
            return new Dictionary<string, object> { ["ok"] = true, ["tankerType"] = tanker.definition.unitName,
                ["receiverBound"] = receiver != null, ["kit"] = 1 };
        }

        private static Aircraft SeatedRx(Dictionary<string, object> args)
        {
            if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null) return null;
            return Has(args, "rx") && !ReferenceEquals(Arg(args, "rxUnit"), me) ? null : me;
        }

        private static NuclearOption.SavedMission.Loadout ArmedLoadout(Aircraft a)
        {
            foreach (StandardLoadout sl in a.definition.aircraftParameters.StandardLoadouts ?? Array.Empty<StandardLoadout>())
                if (sl?.loadout?.weapons != null && sl.loadout.weapons.Exists(w => w != null)) return sl.loadout;
            return null;
        }

        private static Dictionary<string, object> NetPrefab(string type)
        {
            AircraftDefinition def = type == null ? null : Encyclopedia.i.aircraft.Find(d =>
                d != null && d.unitPrefab != null && d.unitName.IndexOf(type, StringComparison.OrdinalIgnoreCase) >= 0);
            if (def == null) return Failure("VanguardAutomation", "netprefab", "no aircraft type matches (is Blueprinter still loading?)");
            var taken = new HashSet<int>();
            foreach (Mirage.NetworkIdentity other in UnityEngine.Resources.FindObjectsOfTypeAll<Mirage.NetworkIdentity>()) taken.Add(other.PrefabHash);
            int assigned = 0, free = 1, before = 0;
            Mirage.NetworkIdentity[] identities = def.unitPrefab.GetComponentsInChildren<Mirage.NetworkIdentity>(true);
            if (identities.Length > 0) before = identities[0].PrefabHash;
            foreach (Mirage.NetworkIdentity identity in identities)
            {
                if (identity.PrefabHash != 0) continue;
                while (!taken.Add(free)) free++;
                identity.PrefabHash = free;
                assigned++;
            }
            return new Dictionary<string, object> { ["ok"] = true, ["type"] = def.unitName, ["identities"] = identities.Length,
                ["hashBefore"] = before, ["hash"] = identities.Length > 0 ? identities[0].PrefabHash : 0, ["assigned"] = assigned };
        }

        private static Dictionary<string, object> SkywellArm(Dictionary<string, object> args)
        {
            Aircraft rx = Rx(args);
            if (rx == null) return Failure("VanguardAutomation", "pitarm", "rx must be a registered aircraft id");
            NuclearOption.SavedMission.Loadout armed = ArmedLoadout(rx);
            if (armed != null) rx.Networkloadout = armed;
            Player player = rx.Player;
            float funds = Number(args, "funds", 0f);
            if (player != null && funds > 0f) player.AddAllocation(funds);
            return new Dictionary<string, object> { ["ok"] = true, ["armed"] = armed != null ? 1 : 0, ["allocation"] = player != null ? player.Allocation : -1f };
        }

        private static Dictionary<string, object> SkywellPit(Dictionary<string, object> args)
        {
            bool radial = Text(args, "via") == "radial";
            Aircraft rx = radial ? SeatedRx(args) : Rx(args);
            if (rx == null) return Failure("VanguardAutomation", "pit", radial ? "via radial needs the seated local aircraft" : "rx must be a registered aircraft id (or equip first)");
            string word = Text(args, "order") ?? "both";
            PitOrder order = word == "fuel" ? PitOrder.Fuel : word == "munitions" ? PitOrder.Munitions : PitOrder.Both;
            int station = (int)Number(args, "station", -1f);
            if (Text(args, "station") == "last")
            {
                station = -1;
                for (int i = rx.weaponStations.Count - 1; i >= 0 && station < 0; i--)
                    if (!SkywellStations.Skip(rx.weaponStations[i]) && rx.weaponStations[i].FullAmmo - rx.weaponStations[i].GetAmmoTotal() > 0) station = i;
            }
            if (radial)
            {
                if (!ModuleServices.TryGet(out ISkywellControl control)) return Failure("VanguardAutomation", "pit", "ISkywellControl is not registered");
                control.SetPitMode((byte)order);
                control.PrioritiseStation(station);
                return new Dictionary<string, object>
                {
                    ["ok"] = true, ["pitOrder"] = (int)SkywellService.OrderOf(rx), ["pitPriority"] = SkywellService.PriorityOf(rx),
                    ["pitAccepted"] = SkywellService.PriorityOf(rx) == station ? 1 : 0, ["pitAvailable"] = control.PitAvailable ? 1 : 0,
                    ["pitMirror"] = (int)control.PitMode,
                };
            }
            bool accepted = SkywellService.SetPrefs(rx, order, station);
            return new Dictionary<string, object> { ["ok"] = true, ["pitOrder"] = (int)order, ["pitPriority"] = station, ["pitAccepted"] = accepted ? 1 : 0 };
        }

        private static Dictionary<string, object> SkywellFly(Dictionary<string, object> args)
        {
            if (SeatedRx(args) == null || tanker == null) return Failure("VanguardAutomation", "seatfly", "needs the seated local aircraft and equip first");
            bool on = Number(args, "on", 1f) > 0f;
            SkywellVisuals.SimHoldTanker = on ? tanker : null;
            return new Dictionary<string, object> { ["ok"] = true, ["flying"] = on ? 1 : 0 };
        }

        private static Dictionary<string, object> SkywellThreatWhen(Aircraft bandit, Dictionary<string, object> args)
        {
            Aircraft victim = Rx(args);
            if (victim == null || bandit == null) return Failure("VanguardAutomation", "threatwhen", "need a registered rx and a bandit");
            float range = Number(args, "range", 6000f), climb = Number(args, "climb", 0f), delay = Number(args, "delay", 0f);
            string seeker = Text(args, "seeker") ?? "IR";
            Action<Aircraft, Aircraft> arm = null;
            arm = (t, r) =>
            {
                if (r != victim) return;
                SkywellService.TransferStarted -= arm;
                if (delay <= 0f) Threat(bandit, victim, range, seeker, climb);
                else t.StartCoroutine(After(delay, () => Threat(bandit, victim, range, seeker, climb)));
            };
            SkywellService.TransferStarted += arm;
            return new Dictionary<string, object> { ["ok"] = true };
        }

        private static System.Collections.IEnumerator After(float seconds, Action action)
        {
            yield return new UnityEngine.WaitForSeconds(seconds);
            action();
        }

        private static Dictionary<string, object> SkywellRxStatus(Dictionary<string, object> args)
        {
            Aircraft rx = Rx(args);
            if (ReferenceEquals(rx, null)) return Failure("VanguardAutomation", "rxstatus", "rx must be a registered aircraft id");
            bool exists = rx != null;
            int leaks = 0;
            if (exists)
                foreach (FuelTank tank in rx.GetFuelTanks())
                    if (LeakRate?.GetValue(tank) is float rate && rate > 0f) leaks++;
            SkywellService.PitTally tally = SkywellService.TallyOf(rx);
            int detached = 0, drainedStations = 0, drainedServed = 0;
            if (exists)
                foreach (UnitPart part in rx.partLookup)
                    if (part != null && part.IsDetached()) detached++;
            if (!ReferenceEquals(rx, null) && Drained.TryGetValue(rx, out int mask))
                for (int i = 0; i < 31; i++)
                    if ((mask & (1 << i)) != 0)
                    {
                        drainedStations++;
                        if (tally.PerStation != null && tally.PerStation[i] > 0) drainedServed++;
                    }
            var status = new Dictionary<string, object>
            {
                ["ok"] = true,
                ["rxAlive"] = exists && !rx.disabled ? 1 : 0,
                ["rxFuel"] = exists ? rx.GetFuelLevel() : -1f,
                ["rxMissing"] = exists ? SkywellService.MissingRounds(rx) : -1,
                ["rxLeaks"] = leaks,
                ["rxStops"] = tally.Stops,
                ["rxHandoffs"] = tally.Handoffs,
                ["rxFuelJobs"] = tally.FuelJobs,
                ["rxPriorityFirst"] = tally.PriorityFirst,
                ["rxPitSeconds"] = tally.Tenths / 10f,
                ["rxOrder"] = (int)SkywellService.OrderOf(rx),
                ["rxDetached"] = detached,
                ["rxDrainedStations"] = drainedStations,
                ["rxDrainedServed"] = drainedServed,
                ["rxDrainedMissed"] = drainedStations - drainedServed,
            };
            for (int i = 0; i < 8; i++) status["rxStn" + i] = tally.PerStation != null ? tally.PerStation[i] : 0;
            return status;
        }

        private static void SkywellStatus(Dictionary<string, object> state)
        {
            state["pitStops"] = VanguardStats.Get("skywell.stops");
            state["pitHandoffs"] = VanguardStats.Get("skywell.handoff");
            state["pitFuelJobs"] = VanguardStats.Get("skywell.fuelJob");
            state["pitBreaks"] = VanguardStats.Get("skywell.hotBreak");
            state["pitZoneLost"] = VanguardStats.Get("skywell.zoneLost");
            state["pitPriorityFirst"] = VanguardStats.Get("skywell.priorityFirst");
            state["pitSeconds"] = VanguardStats.Get("skywell.pitTenths") / 10f;
            state["pitTimeouts"] = VanguardStats.Get("skywell.timeout");
            state["pitAutoReel"] = VanguardStats.Get("skywell.autoReel");
            state["pitRestocks"] = VanguardStats.Get("skywell.restock");

            state["pitBreakHandoffs"] = VanguardStats.Get("skywell.breakHandoffs");
            state["pitBreakFuelJobs"] = VanguardStats.Get("skywell.breakFuelJobs");
            state["pitBreakJobIndex"] = VanguardStats.Get("skywell.breakJobIndex");
            state["holdProbe"] = SkywellVisuals.HoldProbe;
            state["rigProbe"] = SkywellVisuals.Probe;
            state["rigJoints"] = SkywellVisuals.ProbeJoints;

            state["serveGapMax"] = SkywellVisuals.ServeGapMax;
            state["serveGapMin"] = SkywellVisuals.ServeGapMin;
            state["serveGapSamples"] = SkywellVisuals.ServeGapSamples;
            state["armReachMax"] = SkywellVisuals.ProbeReachMax;
            state["boomPlugMax"] = SkywellVisuals.ProbeBoomMax;
            state["wingSpreadMax"] = SkywellVisuals.ProbeSpreadMax;
            state["nacelleTiltMin"] = SkywellVisuals.ProbeTiltMin;
            state["fanTurns"] = SkywellVisuals.ProbeFanTurns;
            state["tetherMax"] = SkywellVisuals.ProbeTetherMax;
            state["minSeparation"] = SkywellVisuals.ProbeMinSeparation;
            if (tanker != null && SkywellBoard.Views.TryGetValue(tanker.persistentID.Id, out SkywellView view))
            {
                state["skywellStateN"] = (int)view.State;
                state["pitJobKindN"] = (int)view.Job;
                state["pitJobIndex"] = view.JobIndex;
                state["pitJobCount"] = view.JobCount;
                state["pitFlags"] = view.Flags;
                state["pitOrder"] = (int)view.Order;
                state["skywellRoundsN"] = view.Rounds;
            }
        }
    }
}
#endif
