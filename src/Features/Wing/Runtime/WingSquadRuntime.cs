using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime;

internal static class WingSquad
{
    internal const int MaxAircraft = 24;
    internal const int MaxWingSize = 4;
    private static readonly Dictionary<Aircraft, Aircraft> owned = new Dictionary<Aircraft, Aircraft>();
    private static readonly List<Aircraft> stale = new List<Aircraft>(MaxAircraft);
    private static readonly HashSet<string> portraitKeys = new HashSet<string>();
    private static readonly HashSet<string> selectionKeys = new HashSet<string>();

    private sealed class Survivor
    {
        internal PilotDismounted Native;
        internal int Outcome;
    }

    private static readonly Dictionary<PersistentID, Survivor> survivors = new Dictionary<PersistentID, Survivor>();

    internal static Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1)
    {
        name = Limit(name, 64);
        callsign = Limit(callsign, 32);
        Sprite file = role == PortraitRole.Pilot ? PilotPortrait.FromFile(callsign) : null;
        if (file != null) return file;
        if ((int)role < 0 || (int)role > 3) role = PortraitRole.Pilot;
        faction = faction == 0 || faction == 1 ? faction : -1;
        string identity = name + "|" + callsign;
        string key = identity + "|" + (int)role + "|" + faction;
        if (!portraitKeys.Contains(key) && portraitKeys.Count >= 128) return null;
        portraitKeys.Add(key);
        return PilotPortrait.ForIdentity(identity, role, faction);
    }

    internal static Sprite PortraitForSelection(int body, int face, int hair, int uniform,
        int accessory, int backdrop, bool preview = false)
    {
        var selection = new PortraitSelection(
            body == 1 ? PortraitBody.Female : PortraitBody.Male, face, hair, uniform, accessory, backdrop);
        if (preview) return PilotPortrait.Preview(selection);
        string key = body + "|" + face + "|" + hair + "|" + uniform + "|" + accessory + "|" + backdrop;
        if (!selectionKeys.Contains(key) && selectionKeys.Count >= 128) return null;
        selectionKeys.Add(key);
        return PilotPortrait.ForSelection(selection);
    }

    internal static Aircraft[] SpawnWingAt(Aircraft target, FactionHQ enemyHq, int seed, int tier,
        int count, string callsign, float ingressX, float ingressZ)
    {
        Prune();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer || target == null || !target.IsServer ||
            target.Player == null || target.disabled || target.NetworkHQ == null ||
            enemyHq == null || enemyHq == target.NetworkHQ || enemyHq.faction == null ||
            FactionHelper.EmptyOrNoFactionOrNeutral(enemyHq.faction.factionName) || count < 1 ||
            count > MaxWingSize || owned.Count + count > MaxAircraft)
            return Array.Empty<Aircraft>();

        AircraftDefinition definition = SelectAirframe(tier);
        Aircraft template = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Aircraft>() : null;
        if (template == null) return Array.Empty<Aircraft>();
        Loadout loadout = InterceptLoadout(definition);
        if (loadout?.weapons == null || loadout.weapons.Count == 0) return Array.Empty<Aircraft>();

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        var map = level != null ? level.LoadedMapSettings : null;
        if (map == null || float.IsNaN(ingressX) || float.IsInfinity(ingressX) ||
            float.IsNaN(ingressZ) || float.IsInfinity(ingressZ) ||
            Math.Abs(ingressX) > map.MapSize.x * 0.5f - 900 ||
            Math.Abs(ingressZ) > map.MapSize.y * 0.5f - 900) return Array.Empty<Aircraft>();
        GlobalPosition global = target.GlobalPosition(), ingress = global;
        ingress.x = ingressX; ingress.z = ingressZ;
        Vector3 offset = (Vector3)(ingress - global);
        if (offset.sqrMagnitude < 9000f * 9000f) return Array.Empty<Aircraft>();
        Vector3 origin = target.transform.position + offset;
        origin.y = Mathf.Max(target.transform.position.y + 700, Datum.LocalSeaY + 1200);
        Vector3 forward = target.transform.position - origin;
        forward.y = 0; forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        AircraftParameters parameters = template.GetAircraftParameters();
        float speed = Mathf.Clamp(parameters.cornerSpeed, parameters.takeoffSpeed * 1.5f,
            Mathf.Max(parameters.takeoffSpeed * 1.5f, parameters.maxSpeed * 0.75f));
        speed = Mathf.Max(100f, speed);
        var result = new List<Aircraft>(count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 position = origin + right * ((i % 2 == 0 ? 1f : -1f) * ((i + 1) / 2) * 300f) - 180f * i * forward;
                if (Physics.Raycast(position + Vector3.up * 5000f, Vector3.down, out RaycastHit hit, 12000f, PhysicsLayers.StaticsMask))
                    position.y = Mathf.Max(position.y, hit.point.y + 900f);
                position.y = Mathf.Max(position.y, Datum.LocalSeaY + 1200f);
                Aircraft aircraft = spawner.SpawnAircraft(
                    player: null, prefab: definition.unitPrefab,
                    loadout: new Loadout { weapons = new List<WeaponMount>(loadout.weapons) },
                    fuelLevel: 1f, livery: default, globalPosition: position.ToGlobalPosition(),
                    rotation: Quaternion.LookRotation(forward, Vector3.up),
                    startingVel: forward * speed, spawningHangar: null, HQ: enemyHq,
                    uniqueName: Limit(callsign, 24) + "-" + (i + 1) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    skill: Mathf.Clamp01(0.40f + Mathf.Clamp(tier, 0, 8) * 0.065f - i * 0.025f),
                    bravery: Mathf.Clamp01(0.65f + Mathf.Clamp(tier, 0, 8) * 0.04f));
                if (aircraft == null) throw new InvalidOperationException("Native ace spawn returned no aircraft.");
                owned.Add(aircraft, target);
                result.Add(aircraft);
                if (aircraft.disabled || aircraft.HasEjected())
                    throw new InvalidOperationException("Native ace spawn returned an unflyable aircraft.");
                if (i == 0) WingSurvivalPerks.RegisterAce(aircraft, tier);
                SurvivorStatus(aircraft.persistentID);
                WakeCombat(aircraft, target);
            }
            return result.ToArray();
        }
        catch (Exception error)
        {
            ReleaseWing(result, destroy: true);
            WingLog.Logger?.LogWarning("[WingSquad] Spawn rolled back: " + error.Message);
            return Array.Empty<Aircraft>();
        }
    }

    internal static bool SetTarget(Aircraft[] wing, Aircraft target)
    {
        if (wing == null || wing.Length > MaxWingSize || target == null || target.disabled ||
            target.Player == null || target.NetworkHQ == null || !target.IsServer || target.HasEjected()) return false;
        bool changed = false;
        foreach (Aircraft aircraft in wing)
        {
            if (aircraft == null || !owned.ContainsKey(aircraft) || !aircraft.IsServer ||
                aircraft.Player != null || aircraft.disabled || aircraft.NetworkHQ == target.NetworkHQ) continue;
            if (owned[aircraft] != target) WakeCombat(aircraft, target);
            owned[aircraft] = target;
            RefreshHuntTrack(aircraft, target);
            Pilot primary = AircraftReadout.PrimaryPilot(aircraft);
            if (primary != null) primary.SetPrimaryTarget(target);
            changed = true;
        }
        return changed;
    }

    internal static void ReleaseWing(IReadOnlyList<Aircraft> wing, bool destroy)
    {
        if (wing == null || wing.Count > MaxAircraft) return;
        for (int i = 0; i < wing.Count; i++)
        {
            Aircraft aircraft = wing[i];
            if (ReferenceEquals(aircraft, null) || !owned.ContainsKey(aircraft)) continue;
            if (destroy || aircraft == null || !aircraft.IsServer || aircraft.Player != null)
                WingSurvivalPerks.RemoveAce(aircraft);
            owned[aircraft] = null;
            if (aircraft == null) { owned.Remove(aircraft); continue; }
            if (!aircraft.IsServer || aircraft.Player != null) { owned.Remove(aircraft); continue; }
            if (destroy)
            {
                owned.Remove(aircraft);
                if (NetworkManagerNuclearOption.i != null)
                    NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(aircraft.Identity, !aircraft.Identity.IsSceneObject);
            }
            else if (!aircraft.disabled) WakeCombat(aircraft, null);
        }
    }

    internal static void Chatter(string callsign, string context, string message)
    {
        if (!ChatterBus.Active) return;
        ChatterBus.Say(ChatterBus.Station(ChatterNet.Enemy, Limit(callsign, 24)),
            "enemy:" + Limit(callsign, 32) + ":" + Limit(context, 64), message, ChatterPriority.Tactical);
    }

    internal static int SurvivorStatus(PersistentID aircraftId)
    {
        if (!survivors.TryGetValue(aircraftId, out Survivor record))
        {
            if (survivors.Count >= 128) return 0;
            survivors.Add(aircraftId, new Survivor());
            return 0;
        }
        if (record.Outcome >= 2) return record.Outcome;
        ObserveSurvivor(record.Native);
        return record.Native == null && record.Outcome == 1 ? 0 : record.Outcome;
    }

    internal static bool RecoverSurvivor(PersistentID aircraftId)
    {
        int status = SurvivorStatus(aircraftId);
        if (status == 2) return true;
        if (status != 1 || !survivors.TryGetValue(aircraftId, out Survivor record) ||
            record.Native == null || !record.Native.IsServer || record.Native.Networkplayer != null) return false;
        record.Outcome = 2;
        record.Native.NetworkunitState = Unit.UnitState.Returned;
        if (NetworkManagerNuclearOption.i != null)
            NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(record.Native.Identity, !record.Native.Identity.IsSceneObject);
        record.Native = null;
        return true;
    }

    internal static void OnSurvivorSpawn(PilotDismounted native) => ObserveSurvivor(native);

    internal static void OnSurvivorStateOrDisable(PilotDismounted native)
    {
        if (MissionProfile.AllowsModule("squad")) ObserveSurvivor(native);
        if (MissionProfile.AllowsModule("wing")) WingSearchAndRescue.Observe(native);
    }

    internal static void OnSurvivorCapture(PilotDismounted native, Unit capturingUnit)
    {
        if (MissionProfile.AllowsModule("squad") && native != null && native.IsServer && native.pilotNumber == 0 && capturingUnit != null &&
            survivors.TryGetValue(native.parentUnit, out Survivor record) && record.Outcome != 3)
        {
            record.Native = native;
            record.Outcome = native.NetworkHQ != null && capturingUnit.NetworkHQ == native.NetworkHQ ? 2 : 4;
        }
        if (MissionProfile.AllowsModule("wing")) WingSearchAndRescue.Captured(native, capturingUnit);
    }

    private static void ObserveSurvivor(PilotDismounted native)
    {
        if (native == null || !native.IsServer || native.pilotNumber != 0 ||
            !survivors.TryGetValue(native.parentUnit, out Survivor record) || record.Outcome >= 2) return;
        record.Native = native;
        if (native.animationState == PilotDismounted.PilotState.dead) record.Outcome = 3;
        else if (native.unitState == Unit.UnitState.Returned) record.Outcome = 2;
        else if (!native.disabled) record.Outcome = 1;
    }

    internal static bool TrySelectTarget(Unit searcher, List<WeaponStation> stations, ref CombatAI.TargetSearchResults result)
    {
        if (!(searcher is Aircraft aircraft) || !aircraft.IsServer || aircraft.Player != null ||
            aircraft.disabled || !owned.TryGetValue(aircraft, out Aircraft target) || target == null)
            return false;
        Pilot targetPilot = AircraftReadout.PrimaryPilot(target);
        if (target.disabled || target.Player == null || targetPilot == null || targetPilot.dead ||
            targetPilot.ejected || target.NetworkHQ == null || target.NetworkHQ == aircraft.NetworkHQ)
        { owned[aircraft] = null; return false; }
        TrackingInfo tracking = RefreshHuntTrack(aircraft, target);
        if (tracking == null || stations == null) return false;
        WeaponStation best = null;
        float opportunity = 0f;
        var power = aircraft.GetPowerSupply();
        for (int i = 0; i < Math.Min(stations.Count, 64); i++)
        {
            WeaponStation station = stations[i];
            if (station == null || station.Cargo || station.Ammo <= 0 || station.WeaponInfo == null ||
                station.WeaponInfo.nuclear ||
                (station.WeaponInfo.energy && (power != null ? power.GetCharge() : 0f) < 0.6f)) continue;
            float value = CombatAI.AnalyzeTarget(station, aircraft, tracking, 0f, -1f, 100f).opportunity;
            if (value <= opportunity) continue;
            opportunity = value; best = station;
        }
        if (best == null) return false;
        result = new CombatAI.TargetSearchResults(target, best, opportunity, result.outOfAmmo);
        return true;
    }

    internal static bool Hunters(Aircraft self, Unit target, List<Aircraft> into)
    {
        if (owned.Count == 0 || !owned.TryGetValue(self, out Aircraft marked) || marked == null) return false;
        if (into != null)
            foreach (KeyValuePair<Aircraft, Aircraft> pair in owned)
                if (!ReferenceEquals(pair.Key, self) && pair.Key != null && !pair.Key.disabled && ReferenceEquals(pair.Value, target))
                    into.Add(pair.Key);
        return true;
    }

    private static readonly List<string> interceptKeys = new List<string>(32);
    private static readonly List<WingLoadoutCatalog.StoreOption> interceptOptions = new List<WingLoadoutCatalog.StoreOption>(32);

    internal static void Reset()
    {
        stale.Clear();
        stale.AddRange(owned.Keys);
        ReleaseWing(stale, destroy: true);
        owned.Clear();
        WingSurvivalPerks.ClearAces();
        stale.Clear();
        portraitKeys.Clear();
        selectionKeys.Clear();
        survivors.Clear();
    }

    private static void WakeCombat(Aircraft aircraft, Aircraft target)
    {
        Pilot pilot = AircraftReadout.PrimaryPilot(aircraft);
        if (pilot == null || pilot.dead || pilot.ejected) return;
        if (target != null) RefreshHuntTrack(aircraft, target);
        pilot.SetPrimaryTarget(target);
        if (pilot.AICombatState != null) pilot.SwitchState(pilot.AICombatState);
        else if (pilot.AIHeloCombatState != null) pilot.SwitchState(pilot.AIHeloCombatState);
    }

    private static TrackingInfo RefreshHuntTrack(Aircraft aircraft, Aircraft target)
    {
        FactionHQ hq = aircraft.NetworkHQ;
        if (!aircraft.IsServer || hq == null || target == null || target.disabled ||
            target.HasEjected() || target.Player == null || target.NetworkHQ == hq ||
            !owned.TryGetValue(aircraft, out Aircraft marked) || marked != target) return null;
        TrackingInfo tracking = hq.GetTrackingData(target.persistentID);
        if (tracking == null) { tracking = new TrackingInfo(target); hq.trackingDatabase[target.persistentID] = tracking; }
        else tracking.UpdateInfo(target.GlobalPosition());
        return tracking;
    }

    private static AircraftDefinition SelectAirframe(int tier)
    {
        var catalogue = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
        string wanted = tier == 1 ? "T/A-30" : tier == 2 ? "CT-7" : tier == 3 ? "FS-12" : tier == 4 ? "FS-20" : tier == 5 ? "KR-67" : null;
        if (catalogue == null || wanted == null) return null;
        for (int i = 0; i < Math.Min(catalogue.Count, 128); i++)
        {
            AircraftDefinition definition = catalogue[i];
            if (definition == null || definition.unitPrefab == null ||
                definition.unitPrefab.GetComponentInChildren<AutopilotPlane>(true) == null) continue;
            string name = definition.unitName ?? "";
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || name.StartsWith(wanted + " ", StringComparison.OrdinalIgnoreCase))
                return definition;
        }
        return null;
    }

    private static Loadout InterceptLoadout(AircraftDefinition definition)
    {
        int pylons = WingLoadoutCatalog.PylonCount(definition);
        if (pylons <= 0 || pylons > 32) return null;
        interceptKeys.Clear();
        bool armed = false;
        for (int i = 0; i < pylons; i++)
        {
            interceptOptions.Clear();
            WingLoadoutCatalog.OptionsFor(definition, i, interceptOptions);
            string key = null; float value = 0f;
            for (int j = 0; j < Math.Min(interceptOptions.Count, 128); j++)
            {
                var option = interceptOptions[j];
                if (option.Cargo || option.AntiAir <= value || option.Ammo == 0) continue;
                value = option.AntiAir; key = option.Key;
            }
            armed |= key != null;
            interceptKeys.Add(key);
        }
        return armed ? WingLoadoutCatalog.FillScratch(definition, interceptKeys) : null;
    }

    private static void Prune()
    {
        stale.Clear();
        foreach (Aircraft aircraft in owned.Keys) if (aircraft == null || aircraft.Player != null) stale.Add(aircraft);
        foreach (Aircraft aircraft in stale) { WingSurvivalPerks.RemoveAce(aircraft); owned.Remove(aircraft); }
        stale.Clear();
    }

    private static string Limit(string value, int length) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Substring(0, Math.Min(value.Length, length));
}

internal sealed class WingSquadService : WingRosterState.ISquadHandler
{
    private WmcWing squadron;

    public bool TryCreatePilot(int seed, out string name, out string callsign, out string background, out int persona)
    {
        var random = new System.Random(seed);
        var kind = (ChatterPersona)random.Next(ChatterPersonas.Count);
        name = PilotIdentity.Name(random.Next);
        callsign = PilotIdentity.Callsign(random.Next, _ => false);
        background = PilotIdentity.Background(random.Next, kind);
        persona = (int)kind;
        return true;
    }

    public Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1) =>
        WingSquad.PersonnelPortrait(name, callsign, role, faction);

    public Aircraft[] SpawnWingAt(Aircraft target, FactionHQ enemyHq, int seed, int tier,
        int count, string callsign, float ingressX, float ingressZ) =>
        WingSquad.SpawnWingAt(target, enemyHq, seed, tier, count, callsign, ingressX, ingressZ);

    public bool SetWingTarget(Aircraft[] wing, Aircraft target) => WingSquad.SetTarget(wing, target);
    public void ReleaseWing(Aircraft[] wing, bool destroy) => WingSquad.ReleaseWing(wing, destroy);
    public void Chatter(string callsign, string context, string message) => WingSquad.Chatter(callsign, context, message);
    public int SurvivorStatus(PersistentID aircraftId) => WingSquad.SurvivorStatus(aircraftId);
    public bool RecoverSurvivor(PersistentID aircraftId) => WingSquad.RecoverSurvivor(aircraftId);
    public int AbilityMask(Aircraft aircraft) => WingSurvivalPerks.AceAbilityMask(aircraft);

    public Sprite PortraitForSelection(int body, int face, int hair, int uniform,
        int accessory, int backdrop, bool preview = false) =>
        WingSquad.PortraitForSelection(body, face, hair, uniform, accessory, backdrop, preview);

    public bool TryGetCustomPilot(string callsign, out WingPilotRecord record)
    {
        record = default;
        CustomPilotRecord r = string.IsNullOrWhiteSpace(callsign) ? null : WingSavedPilots.Store.Find(callsign);
        if (r == null || string.IsNullOrEmpty(r.Callsign)) return false;
        PortraitSelection look = r.Selection;
        record = new WingPilotRecord
        {
            Name = r.Name ?? string.Empty,
            Callsign = r.Callsign,
            DialogueTag = r.ResolvedDialogueTag ?? string.Empty,
            Persona = (int)r.Persona,
            Background = r.Background ?? string.Empty,
            Xp = r.Xp,
            Kills = r.Kills,
            Sorties = r.Sorties,
            HasPortrait = r.HasCustomPortrait,
            Body = (int)look.Body,
            Face = look.Face,
            Hair = look.Hair,
            Uniform = look.Uniform,
            Accessory = look.Accessory,
            Backdrop = look.Backdrop,
            File = PilotPortrait.FromFile(r.Callsign),
        };
        return true;
    }

    public string[] SavedPilotCallsigns()
    {
        IReadOnlyList<CustomPilotRecord> records = WingSavedPilots.Store.Records;
        var names = new string[records.Count];
        for (int i = 0; i < names.Length; i++) names[i] = records[i].Callsign;
        return names;
    }

    public void BuildSquadron(int page, AvFlow flow, AvConsole console, Action<AvFlow> buildInsignia = null)
    {
        var s = squadron = new WmcWing();
        s.Build(flow, flow.Ticker, page, buildInsignia);
        flow.Ticker.Add(page, AvTickRate.Fast, () =>
        {
            WmcPanel panel = WmcPanel.Instance;
            if (panel == null) return;
            panel.FillContext();
            s.Refresh(panel.Context);
        });
        console.PageChanged += _ => { WmcNameField.BlurAny(); AvPopup.CloseAny(); };
    }

    public string SquadronLine => squadron == null ? null
        : squadron.Alert ?? (WingToast.Last != null && Time.unscaledTime - WingToast.LastAt < 6f ? WingToast.Last : squadron.Hint);
}
