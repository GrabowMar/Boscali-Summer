using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Sof;
using NuclearOption.Networking;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed partial class SofService
{
    private const int MaximumReveals = 8, MaximumPulse = 48, MaximumPulsesPerTick = 2;
    private const float PulseSeconds = 20f;

    private sealed class RevealJob { public float X, Z, Radius, Until, Next; }
    private sealed class LaseRef { public int Count; public bool Owned; }

    private readonly HashSet<uint> pulsed = new HashSet<uint>();
    private int passPulses, passRevealed, pulseCursor;

    private sealed partial class FactionSof
    {
        public readonly List<RevealJob> Reveals = new List<RevealJob>(MaximumReveals);
        public readonly Dictionary<int, Unit> Lased = new Dictionary<int, Unit>(4);

        public readonly Dictionary<Unit, LaseRef> LaseRefs = new Dictionary<Unit, LaseRef>(4);
        public float NextHeldPulse, TapUntil;

        public readonly List<KeyValuePair<int, SofEvent>> Ring = new List<KeyValuePair<int, SofEvent>>(3);
        public int EventSeq;
    }

    partial void ResetEffects()
    {
        foreach (var pair in factions)
        {
            FactionSof f = pair.Value;
            foreach (var held in new List<KeyValuePair<Unit, LaseRef>>(f.LaseRefs)) if (held.Value.Owned) Unlase(f, held.Key);
            f.Lased.Clear();
            f.LaseRefs.Clear();
            f.Reveals.Clear();
        }
    }

    partial void RecordEvent(FactionSof f, SofEvent e)
    {
        f.Ring.Add(new KeyValuePair<int, SofEvent>(++f.EventSeq, e));
        while (f.Ring.Count > SofWire.MaxEvents) f.Ring.RemoveAt(0);
    }

    partial void TickEffects(FactionSof f, float now)
    {
        pulsed.Clear(); passPulses = 0; passRevealed = 0;
        RunReveals(f, now);
        if (f.Desk.Held.Count > 0 && now >= f.NextHeldPulse && passPulses < MaximumPulsesPerTick)
        {
            f.NextHeldPulse = now + SofRules.HeldRevealPulseSeconds;
            foreach (HeldBuilding h in f.Desk.Held) Pulse(f, h.X, h.Z, SofRules.HeldObserveRadius, false);
        }
    }

    private void StartReveal(FactionSof f, float x, float z, float radius, float seconds)
    {
        if (f.Reveals.Count >= MaximumReveals) f.Reveals.RemoveAt(0);
        f.Reveals.Add(new RevealJob { X = x, Z = z, Radius = radius, Until = SupportManager.MissionNow() + seconds, Next = 0f });
        Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " RECON reveals " + Mathf.RoundToInt(radius) + " m for " + Mathf.RoundToInt(seconds) + " s.");
    }

    private void RunReveals(FactionSof f, float now)
    {
        for (int i = f.Reveals.Count - 1; i >= 0; i--)
        {
            RevealJob job = f.Reveals[i];
            if (now >= job.Until) { f.Reveals.RemoveAt(i); continue; }
            if (now < job.Next) continue;
            if (passPulses >= MaximumPulsesPerTick) break;
            job.Next = now + PulseSeconds;
            Pulse(f, job.X, job.Z, job.Radius, true);
        }
    }

    private void Pulse(FactionSof f, float x, float z, float radius, bool includeBuildings)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || all.Count == 0) return;
        float r2 = radius * radius;
        passPulses++;

        int n = all.Count, span = Math.Min(n, MaximumScanUnits), start = n > span ? pulseCursor % n : 0;
        if (n > span) pulseCursor = start + span;
        for (int k = 0; k < span && passRevealed < MaximumPulse; k++)
        {
            Unit unit = all[(start + k) % n];
            if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == f.Owner || unit is Aircraft || unit is Missile) continue;
            if (!(unit is GroundVehicle) && !(includeBuildings && unit is Building building && !(building.definition is BuildingDefinition def && def.buildingType == BuildingType.CIV))) continue;
            GlobalPosition p = unit.transform.position.ToGlobalPosition();
            float dx = (float)p.x - x, dz = (float)p.z - z;
            if (dx * dx + dz * dz > r2 || !pulsed.Add(unit.persistentID.Id)) continue;
            try { f.Owner.RpcUpdateTrackingInfo(unit.persistentID); passRevealed++; }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Reveal refused: " + e.Message); return; }
        }
    }

    private bool Lase(FactionSof f, int slot, uint key, bool on)
    {
        try
        {
            if (on)
            {
                if (!f.Obs.TryUnit(key, out Unit unit) || unit.disabled) return false;
                if (f.Lased.TryGetValue(slot, out Unit previous)) { f.Lased.Remove(slot); ReleaseLase(f, previous); }
                if (!f.LaseRefs.TryGetValue(unit, out LaseRef held))
                {
                    held = new LaseRef { Owned = !f.Owner.IsTargetLased(unit) };
                    if (held.Owned) f.Owner.UpdateLasedState(unit, true);
                    f.LaseRefs[unit] = held;
                }
                held.Count++;
                f.Lased[slot] = unit;
                Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " " + SofRules.Callsign(slot) + " lases " + unit.UniqueName + ".");
                return true;
            }
            if (f.Lased.TryGetValue(slot, out Unit mine)) { f.Lased.Remove(slot); ReleaseLase(f, mine); }
            manager.WithdrawSofPost(f.Owner, SupportActionId.SofLase, slot);
            return true;
        }
        catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Lase failed: " + e.Message); return false; }
    }

    private static void ReleaseLase(FactionSof f, Unit unit)
    {
        if (!f.LaseRefs.TryGetValue(unit, out LaseRef held) || --held.Count > 0) return;
        f.LaseRefs.Remove(unit);
        if (held.Owned) Unlase(f, unit);
    }

    private static void Unlase(FactionSof f, Unit unit)
    {
        try
        {
            if (unit != null && !unit.disabled && f.Owner != null && f.Owner.IsTargetLased(unit)) f.Owner.UpdateLasedState(unit, false);
        }
        catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Unlase failed: " + e.Message); }
    }

    private bool Sabotage(FactionSof f, AnchorSub sub, uint key) =>
        f.Obs.TryUnit(key, out Unit target) && SabotageUnit(f, sub, target);

    private bool SabotageUnit(FactionSof f, AnchorSub sub, Unit unit)
    {
        if (unit == null || unit.disabled) return false;
        try
        {
            List<UnitPart> parts = unit.GetAllParts();
            if (parts == null || parts.Count == 0 || parts.Count > 256) return false;
            int hit = 0;
            for (int i = 0; i < parts.Count && !unit.disabled; i++)
            {
                UnitPart part = parts[i];
                if (part == null || part.IsDetached() || !part.criticalPart) continue;
                part.TakeDamage(0f, 0f, 0f, 0f, 100000f, default(PersistentID));
                hit++;
            }

            if (hit == 0 && unit is GroundVehicle)
                for (int i = 0; i < parts.Count && !unit.disabled; i++)
                {
                    UnitPart part = parts[i];
                    if (part == null || part.IsDetached()) continue;
                    part.TakeDamage(0f, 0f, 0f, 0f, 100000f, default(PersistentID));
                    hit++;
                }
            if (hit == 0) return false;
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " sabotaged " + sub + " " + unit.UniqueName + ".");
            return true;
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("[Support.Sof] Sabotage failed: " + e.Message);
            return false;
        }
    }

    private bool Tap(FactionSof f, uint key, float seconds)
    {
        float now = SupportManager.MissionNow();
        f.TapUntil = Mathf.Max(f.TapUntil, now + seconds);
        bool applied = cyber != null && cyber.AddTraceCut(f.Owner, unchecked((int)key & 0x7FFFFFFF), seconds);
        Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " NETWORK TAP for " + Mathf.RoundToInt(seconds) + " s" + (applied ? "." : " (no CYBER desk: nothing to cut)."));
        return true;
    }
}

internal sealed partial class SofService
{
    private readonly Dictionary<int, bool> heliCache = new Dictionary<int, bool>(16);
    private readonly List<Player> playerScratch = new List<Player>(16);

    partial void TickLift(FactionSof f, float now)
    {
        bool work = false;
        for (int i = 0; i < f.Desk.Teams.Length && !work; i++) work = f.Desk.Teams[i].Active && (f.Desk.Teams[i].LiftWaiting || f.Desk.Teams[i].Carried);
        if (!work) return;
        List<Player> players = f.Owner.GetPlayers(false);
        if (players == null) return;
        playerScratch.Clear();
        for (int i = 0; i < players.Count && playerScratch.Count < 16; i++) playerScratch.Add(players[i]);
        f.Desk.BeginHeliPass();
        foreach (Player player in playerScratch)
        {
            if (player == null) continue;
            ulong id = PlayerIdentity.Of(player);
            Aircraft aircraft = player.Aircraft;
            if (id == PlayerIdentity.None || aircraft == null || aircraft.disabled || !IsHelicopter(aircraft)) continue;
            int heli = unchecked((int)aircraft.persistentID.Id);
            if (heli == 0) continue;
            GlobalPosition p = aircraft.transform.position.ToGlobalPosition();
            f.Desk.NoteHeli(heli, id, (float)p.x, (float)p.z, Landed(aircraft));
        }
        f.Desk.EndHeliPass();
    }

    private bool IsHelicopter(Aircraft aircraft)
    {
        int id = aircraft.GetInstanceID();
        if (heliCache.TryGetValue(id, out bool known)) return known;
        if (heliCache.Count > 64) heliCache.Clear();
        bool heli = aircraft.GetComponentInChildren<RotorShaft>(true) != null;
        heliCache[id] = heli;
        return heli;
    }

    private static bool Landed(Aircraft aircraft) => aircraft.IsLanded() || (aircraft.radarAlt < 3f && Mathf.Abs(aircraft.speed) < 1.5f);

    internal void NoteKill(Unit target)
    {
        if (!GameAccess.IsServer() || factions.Count == 0 || target == null || target.NetworkHQ == null || !(target is GroundVehicle)) return;
        GlobalPosition p = target.transform.position.ToGlobalPosition();
        foreach (var pair in factions)
        {
            if (pair.Key == target.NetworkHQ) continue;
            if (pair.Value.Desk.CoverKill((float)p.x, (float)p.z) > 0)
                Plugin.Logger?.LogInfo("[Support.Sof] " + pair.Key.name + " cover kill near a pinned team.");
        }
    }

    internal bool FirePost(FactionHQ owner, TaskedLaunchJob job)
    {
        if (!factions.TryGetValue(owner, out FactionSof f) || job.Call.MarkCount == 0) return false;
        int slot = job.Call.MarkAt(0).Id - 1;
        if (slot < 0 || slot >= SofRules.MaxTeams) return false;
        if (job.Action == SupportActionId.SofCover) return f.Desk.CoverClaimed(slot, job.Pilot);
        return f.Desk.IsLasing(slot);
    }
}

internal sealed partial class SofService
{
    private sealed partial class FactionSof
    {
        public readonly Dictionary<ulong, string> Labels = new Dictionary<ulong, string>();
    }

    private string ControllerOf(FactionSof f, ulong raiser)
    {
        if (raiser == SpaceContacts.WatchOfficerId || raiser == PlayerIdentity.None) return "";
        if (f.Labels.TryGetValue(raiser, out string known)) return known;
        string label = SpaceWire.Clean(manager.PlayerLabel(f.Owner, raiser), SofWire.MaxController);
        if (label.Length > 0 && f.Labels.Count < SpaceContacts.MaxPlayers) f.Labels[raiser] = label;
        return label;
    }

    internal bool FillState(Player viewer, SofStateData into)
    {
        into.Active = false; into.TeamCap = 0; into.TapIntrusions = 0; into.TapUntil = 0f; into.SweepEndsAt = into.SweepReadyAt = 0f;
        into.Camps.Clear(); into.Teams.Clear(); into.Targets.Clear(); into.Held.Clear(); into.Enemies.Clear(); into.Events.Clear();
        if (viewer == null || viewer.HQ == null || manager == null || manager.Settings == null || !manager.Settings.SofEnabled.Value || !factions.TryGetValue(viewer.HQ, out FactionSof f)) return false;
        float now = SupportManager.MissionNow();
        SofDesk desk = f.Desk;
        into.Active = true;
        ulong viewerId = PlayerIdentity.Of(viewer);
        into.TeamCap = (byte)Math.Min(SofRules.MaxTeams, desk.TeamCap);
        into.SweepEndsAt = desk.SweepEndsAt > now ? desk.SweepEndsAt : 0f;
        into.SweepReadyAt = desk.SweepReadyAt > now ? desk.SweepReadyAt : 0f;
        foreach (CampSlot slot in f.Slots)
        {
            if (into.Camps.Count >= SofWire.MaxCamps || !f.Camps.TryPosition(slot.Index, out float x, out float z)) continue;
            into.Camps.Add(new SofCampRow { Health = f.Camps.Health(slot.Index), X = x, Z = z });
        }
        foreach (SofTeam t in desk.Teams)
        {
            if (!t.Active || into.Teams.Count >= SofWire.MaxTeams) continue;
            float ends = t.State == TeamState.Raising ? t.RaiseEndsAt : t.State == TeamState.OnSite ? t.OnSiteEnd : t.State == TeamState.Recovering ? t.RecoverUntil :
                t.State == TeamState.Pinned ? Math.Max(t.PinDeadline, t.CoverUntil) : 0f;
            into.Teams.Add(new SofTeamRow
            {
                Slot = (byte)t.Slot, State = t.State, Insert = t.Insert, Push = t.PushOn, Hold = t.HoldOn, Wounded = t.Wounded, LiftWaiting = t.LiftWaiting, Carried = t.Carried,
                Lasing = t.LaseActive, HasDest = t.HasDest, Exploit = t.Exploit, Mine = viewerId != PlayerIdentity.None && t.Raiser == viewerId, Hunted = t.HuntedUntil > now, Controller = ControllerOf(f, t.Raiser),
                X = t.X, Z = t.Z, DestX = t.DestX, DestZ = t.DestZ, TargetX = t.TargetX, TargetZ = t.TargetZ,
                Exposure = (byte)Mathf.Clamp(Mathf.RoundToInt(t.Exposure), 0, 100), Ammo = (byte)Mathf.Clamp(Mathf.RoundToInt(t.Ammo), 0, 100),
                Odds = (byte)Mathf.Clamp(t.Odds, 0, 100), Mission = t.Mission, TargetId = t.TargetId, EndsAt = ends
            });
        }
        foreach (SofTarget n in desk.Visible)
        {
            if (into.Targets.Count >= SofWire.MaxTargets) break;
            into.Targets.Add(new SofTargetRow { Id = n.Id, Kind = n.Kind, Sub = n.Sub, X = n.X, Z = n.Z, Exploit = SofRules.Exploit(n.Kind, n.Sub), Resisted = SofRules.Resisted(n.Kind, n.Sub) });
        }
        foreach (HeldBuilding h in desk.Held)
        {
            if (into.Held.Count >= SofWire.MaxHeld) break;
            into.Held.Add(new SofHeldRow { Id = h.Id, X = h.X, Z = h.Z, Until = h.Until });
        }
        FillEnemies(viewer.HQ, f, now, into);
        if (f.TapUntil > now)
        {
            into.TapUntil = f.TapUntil;
            into.TapIntrusions = (byte)Math.Min(255, cyber != null ? cyber.EnemyIntrusionCount(viewer.HQ) : 0);
        }
        for (int i = 0; i < f.Ring.Count && into.Events.Count < SofWire.MaxEvents; i++)
        {
            SofEvent e = f.Ring[i].Value;
            into.Events.Add(new SofEventRow { Seq = f.Ring[i].Key, Kind = e.Kind, Slot = (byte)e.Slot, Mission = e.Mission });
        }
        return true;
    }

    private void FillEnemies(FactionHQ viewer, FactionSof mine, float now, SofStateData into)
    {
        foreach (SofHostile h in mine.Desk.Hostiles)
        {
            if (into.Enemies.Count >= SofWire.MaxEnemies) return;
            into.Enemies.Add(new SofEnemyRow { X = h.X, Z = h.Z, Near = true, Hunted = h.Hunted });
        }
        SpaceObservations obs = space != null ? space.ObservationsFor(viewer) : null;
        if (obs == null) return;
        foreach (var pair in factions)
        {
            if (pair.Key == viewer) continue;
            foreach (SofTeam t in pair.Value.Desk.Teams)
            {
                if (!t.Active || t.Carried || (t.State != TeamState.Moving && t.State != TeamState.OnSite && t.State != TeamState.Pinned && t.State != TeamState.Returning)) continue;
                if (into.Enemies.Count >= SofWire.MaxEnemies) return;
                if (obs.Covers(t.X, t.Z, now) && !Detected(mine, pair.Value.Key, t.Slot)) into.Enemies.Add(new SofEnemyRow { X = t.X, Z = t.Z });
            }
        }
    }

    private static bool Detected(FactionSof mine, int key, int slot)
    {
        foreach (SofHostile h in mine.Desk.Hostiles) if (h.Attacker == key && h.Slot == slot) return true;
        return false;
    }

    internal SofResult Verb(Player player, in SpaceCommand command)
    {
        if (!GameAccess.IsServer() || player == null || player.HQ == null || manager == null || manager.Settings == null || !manager.Settings.Enabled.Value ||
            !manager.Settings.SofEnabled.Value || !factions.TryGetValue(player.HQ, out FactionSof f)) return new SofResult(SofOutcome.Unavailable);
        ulong op = PlayerIdentity.Of(player);
        if (op == PlayerIdentity.None) return new SofResult(SofOutcome.Unavailable);
        switch (command.Kind)
        {
            case SpaceCommandKind.SofSweep:
                return f.Desk.Sweep(op);
            case SpaceCommandKind.SofRaise:
                return new SofResult(SofOutcome.TrainOnly);
            case SpaceCommandKind.SofOrder:
                return SofCodes.TryUnpackOrder(command.Target, out int slot, out TeamVerb verb) ? f.Desk.Order(op, slot, verb) : new SofResult(SofOutcome.BadOrder);
            case SpaceCommandKind.SofMission:
                if (command.Ids == null || command.Ids.Length != 2 || !SofCodes.TryUnpackMission(command.Ids[0], out int mslot, out MissionKind kind)) return new SofResult(SofOutcome.NoTarget);
                if (kind == MissionKind.Recon)
                    return SofCodes.TryUnpackPoint(command.Ids[1], out float px, out float pz) ? f.Desk.Send(op, mslot, kind, 0, px, pz) : new SofResult(SofOutcome.OutOfTheater);
                return f.Desk.Send(op, mslot, kind, command.Ids[1], 0f, 0f);
            case SpaceCommandKind.SofDivert:
                if (command.Ids == null || command.Ids.Length != 2 || command.Ids[0] < 0 || command.Ids[0] >= SofRules.MaxTeams) return new SofResult(SofOutcome.NoTeam);
                return SofCodes.TryUnpackPoint(command.Ids[1], out float dx, out float dz) ? f.Desk.Divert(op, command.Ids[0], dx, dz) : new SofResult(SofOutcome.OutOfTheater);
            default:
                return new SofResult(SofOutcome.Unavailable);
        }
    }
}

internal sealed partial class SofService
{
    private const float FobSeconds = OpsRules.FobSeconds;

    private sealed partial class FactionSof
    {
        public float FobUntil;
        public int FobHeldId;
        public Unit FobSupply, FobFuel;
    }

    internal event Action<FactionHQ, SofEvent> Observed;

    partial void TickFob(FactionSof f, float now)
    {
        if (f.FobUntil <= 0f) return;
        bool held = false;
        foreach (HeldBuilding h in f.Desk.Held) if (h.Id == f.FobHeldId) { held = true; break; }
        if (now >= f.FobUntil || !held) EndFob(f, held ? "expired" : "the building was retaken or destroyed");
    }

    internal bool TryHeldTarget(FactionHQ owner, int heldId, out OpTarget target)
    {
        target = default;
        if (owner == null || !factions.TryGetValue(owner, out FactionSof f)) return false;
        foreach (HeldBuilding h in f.Desk.Held)
            if (h.Id == heldId) { target = new OpTarget(h.Id, h.X, h.Z, 0); return true; }
        return false;
    }

    internal bool FobUp(FactionHQ owner) => owner != null && factions.TryGetValue(owner, out FactionSof f) && f.FobUntil > SupportManager.MissionNow();

    internal int HeldNear(FactionHQ owner, float x, float z, float within)
    {
        if (!TryDesk(owner, out SofDesk desk)) return 0;
        int best = 0;
        float bestD = within;
        foreach (HeldBuilding h in desk.Held)
        {
            float d = SofRules.Distance(x, z, h.X, h.Z);
            if (d <= bestD) { bestD = d; best = h.Id; }
        }
        return best;
    }

    internal FrontOutcome CheckFob(FactionHQ owner, bool hasPoint, float x, float z)
    {
        if (owner == null || !factions.ContainsKey(owner)) return FrontOutcome.Unavailable;
        if (FobUp(owner)) return FrontOutcome.FobMax;
        return (hasPoint ? HeldNear(owner, x, z, FrontRules.FobPickMetres) : FirstHeldId(owner)) != 0 ? FrontOutcome.None : FrontOutcome.NoHeldBuilding;
    }

    internal bool StartFob(FactionHQ owner, int heldId, out float until)
    {
        until = 0f;
        if (owner == null || !factions.TryGetValue(owner, out FactionSof f) || !TryHeldTarget(owner, heldId, out OpTarget spot)) return false;
        float now = SupportManager.MissionNow();
        until = Mathf.Max(f.FobUntil, now) + FobSeconds;
        if (f.FobUntil > now && f.FobHeldId != heldId) DiscardFobVehicles(f);
        f.FobUntil = until; f.FobHeldId = heldId;
        f.Desk.FobActive = true; f.Desk.FobX = spot.X; f.Desk.FobZ = spot.Z;
        f.Desk.ExtendHeld(heldId, until);
        if (SupportTargeting.TryMapPoint(new GlobalPosition(spot.X, 0f, spot.Z), out Vector3 ground))
        {
            GlobalPosition at = ground.ToGlobalPosition();
            f.FobSupply = EnsureFobVehicle(owner, f.FobSupply, at, false, 0);
            f.FobFuel = EnsureFobVehicle(owner, f.FobFuel, at, true, 1);
        }
        Plugin.Logger?.LogInfo("[Support.Sof] " + owner.name + " FOB up on held building " + heldId + " until " + (int)until + " s, rearm=" + (f.FobSupply != null ? "yes" : "no") + ", refuel=" + (f.FobFuel != null ? "yes" : "no") + ".");
        return true;
    }

    private Unit EnsureFobVehicle(FactionHQ owner, Unit current, GlobalPosition at, bool fuel, int ordinal)
    {
        if (current != null && !current.disabled) return current;
        if (!ReferenceEquals(current, null)) spawner.DiscardGroup(current);
        return spawner.TryCreateFobSupply(owner, ordinal, at, fuel, out Unit made) ? made : null;
    }

    private void DiscardFobVehicles(FactionSof f)
    {
        if (!ReferenceEquals(f.FobSupply, null)) spawner.DiscardGroup(f.FobSupply);
        if (!ReferenceEquals(f.FobFuel, null)) spawner.DiscardGroup(f.FobFuel);
        f.FobSupply = null; f.FobFuel = null;
    }

    private void EndFob(FactionSof f, string why)
    {
        f.FobUntil = 0f; f.FobHeldId = 0;
        f.Desk.FobActive = false;
        DiscardFobVehicles(f);
        Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " FOB ended: " + why + ".");
    }
}

internal sealed partial class SofService
{
    internal const float PerkReconRadius = 2000f, PerkReconSeconds = 300f;

    internal const float PerkSabotageReach = 1000f;

    private bool HasLiveCamp(FactionSof f) => f != null && f.Camps != null && f.Camps.LiveCount() > 0;

    internal SupportResult PerkRecon(FactionHQ owner, GlobalPosition at, float power)
    {
        if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionSof f) || !HasLiveCamp(f)) return SupportResult.NoCamp;
        StartReveal(f, (float)at.x, (float)at.z, PerkReconRadius * power, PerkReconSeconds * power);
        return SupportResult.Accepted;
    }

    internal SupportResult PerkSabotage(FactionHQ owner, GlobalPosition at, float power, out bool succeeded)
    {
        succeeded = false;
        if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionSof f) || !HasLiveCamp(f)) return SupportResult.NoCamp;
        FillEnemyAnchors(f);
        Unit best = null;
        AnchorSub bestSub = AnchorSub.Uplink;
        float bestSq = PerkSabotageReach * PerkSabotageReach;
        for (int i = 0; i < enemyAnchors.Count; i++)
        {
            Unit unit = enemyAnchors[i].Value;
            if (unit == null || unit.disabled || UplinkSpawner.Down(unit, unit.NetworkHQ)) continue;
            GlobalPosition p = unit.transform.position.ToGlobalPosition();
            float dx = (float)(p.x - at.x), dz = (float)(p.z - at.z);
            float sq = dx * dx + dz * dz;
            if (sq > bestSq) continue;
            bestSq = sq; best = unit; bestSub = enemyAnchors[i].Key;
        }
        if (best == null) return SupportResult.NoAnchor;
        float odds = PerkPower.SabotageOdds(power, f.Camps.LiveCount());
        if (f.Rng.NextDouble() >= odds)
        {
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " SABOTAGE STRIKE failed its roll (" + Mathf.RoundToInt(odds * 100f) + " %).");
            return SupportResult.Accepted;
        }
        succeeded = SabotageUnit(f, bestSub, best);
        return succeeded ? SupportResult.Accepted : SupportResult.SpawnFailed;
    }

    internal SupportResult PerkDirectAction(Player pilot, GlobalPosition at, float power)
    {
        FactionHQ owner = pilot != null ? pilot.HQ : null;
        ulong op = PlayerIdentity.Of(pilot);
        if (!GameAccess.IsServer() || owner == null || op == PlayerIdentity.None || !factions.TryGetValue(owner, out FactionSof f)) return SupportResult.NoReadyTeam;
        SofDesk desk = f.Desk;
        if (!desk.TryReadyTeam(op, out int slot)) return SupportResult.NoReadyTeam;
        if (!DirectAction.TryNearest(desk.Visible, t => HighValue(f, t), (float)at.x, (float)at.z, out SofTarget target)) return SupportResult.NoHighValue;
        int odds = DirectAction.OddsPercent(power, desk.Afield);
        SofResult result = desk.Raid(op, slot, target, DirectAction.Seconds(power), odds);
        if (!result.Ok) return SupportResult.NoReadyTeam;
        Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " " + SofRules.Callsign(slot) + " DIRECT ACTION on " + SofWords.Target(target.Kind, target.Sub, target.Id) + ": " +
            Mathf.RoundToInt(DirectAction.Seconds(power)) + " s, " + odds + " %.");
        return SupportResult.Accepted;
    }

    private static bool HighValue(FactionSof f, SofTarget t)
    {
        if (t.Kind == TargetKind.Anchor) return true;
        if (t.Kind != TargetKind.Ground || !f.Obs.TryUnit(t.Key, out Unit unit) || unit.disabled) return false;
        return unit.definition is VehicleDefinition d && (d.vehicleType == VehicleType.RDR || d.vehicleType == VehicleType.R_SAM || d.vehicleType == VehicleType.IR_SAM);
    }
}

internal sealed partial class SofService
{
    internal bool TryGroundInfo(FactionHQ owner, uint key, out float value, out WatchKind kind)
    {
        value = 0f; kind = WatchKind.Other;
        if (owner == null || !factions.TryGetValue(owner, out FactionSof f) || !f.Obs.TryUnit(key, out Unit unit) || unit == null || unit.disabled) return false;
        UnitDefinition definition = unit.definition;
        if (definition == null) return false;
        value = definition.value;
        kind = WatchOfficerPolicy.KindOf(definition.code, definition.roleIdentity.antiSurface, definition.roleIdentity.antiAir);
        return true;
    }

    internal int FirstHeldId(FactionHQ owner) => TryDesk(owner, out SofDesk desk) && desk.Held.Count > 0 ? desk.Held[0].Id : 0;
}
