using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The part of ARES that lists every spawnable unit and kit, places them on land, water or in the air for a chosen side,
/// and undoes or clears what it placed.
/// </summary>
internal sealed partial class AresHost
{
    private const int MaxBatches = 256, MaxRecent = 6;

    public readonly struct RecentPick
    {
        public readonly AresKind Kind;
        public readonly int Index;
        public readonly string Name;

        public RecentPick(AresKind kind, int index, string name)
        {
            Kind = kind;
            Index = index;
            Name = name;
        }
    }

    public static readonly string[] FormationLabels = { "Line", "Wedge", "Col", "Vee", "Ring" };
    public static readonly string[] SpacingLabels = { "Tight", "Std", "Wide" };

    private readonly struct AllEntry
    {
        public readonly AresKind Kind;
        public readonly int Index;
        public readonly string Name;
        public readonly string Detail;

        public AllEntry(AresKind kind, int index, string name, string detail)
        {
            Kind = kind;
            Index = index;
            Name = name;
            Detail = detail;
        }
    }

    public int Side { get; set; }
    public bool AllKinds { get; set; }
    public AresKind Kind { get; set; } = AresKind.Ground;
    public int Item { get; set; }
    public int Count { get => count; set => count = Mathf.Clamp(value, 1, 12); }
    public float Altitude { get => altitude; set => altitude = Mathf.Clamp(value, 300f, 12000f); }
    public AresFormation Formation { get; set; } = AresFormation.Line;
    public int SpacingPreset { get; set; } = 1;
    public bool SpawnParked { get; set; }
    public float SpawnSkill { get => spawnSkill; set => spawnSkill = Mathf.Clamp(value, 0.1f, 1f); }
    public bool SpawnInvulnerable { get; set; }
    private int count = 1;
    private float altitude = 1500f;
    private float spawnSkill = 0.75f;

    private readonly Dictionary<AresKind, List<UnitDefinition>> catalogs = new Dictionary<AresKind, List<UnitDefinition>>();
    private List<AllEntry> allCatalog;
    private readonly List<List<Unit>> batches = new List<List<Unit>>();
    private readonly List<RecentPick> recentPicks = new List<RecentPick>(MaxRecent);

    public int RecentCount => recentPicks.Count;

    public RecentPick RecentAt(int i) => i >= 0 && i < recentPicks.Count ? recentPicks[i] : default;

    public string ArmRecent(int i)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (i < 0 || i >= recentPicks.Count) return Say("No recent pick.");
        RecentPick pick = recentPicks[i];
        AllKinds = false;
        Kind = pick.Kind;
        Item = pick.Index;
        if (Item < 0 || Item >= ItemCount) return Say("That unit is no longer available.");
        return EnsureArmedPlace();
    }

    private void RecordRecent(AresKind kind, int index, string name)
    {
        for (int i = recentPicks.Count - 1; i >= 0; i--)
        {
            if (recentPicks[i].Kind == kind && recentPicks[i].Index == index)
                recentPicks.RemoveAt(i);
        }
        recentPicks.Insert(0, new RecentPick(kind, index, name));
        if (recentPicks.Count > MaxRecent) recentPicks.RemoveAt(recentPicks.Count - 1);
    }

    public int Spawned
    {
        get
        {
            int n = 0;
            foreach (List<Unit> batch in batches)
                foreach (Unit unit in batch)
                    if (unit != null) n++;
            return n;
        }
    }

    public List<UnitDefinition> Catalog(AresKind kind)
    {
        if (catalogs.TryGetValue(kind, out List<UnitDefinition> list)) return list;
        list = new List<UnitDefinition>();
        Encyclopedia book = Encyclopedia.i;
        if (book != null)
        {
            bool events = MissionManager.AllowEventContent;
            void Take<T>(List<T> source) where T : UnitDefinition
            {
                if (source == null) return;
                foreach (T definition in source)
                    if (definition != null && definition.unitPrefab != null && definition.IsAllowed(events)) list.Add(definition);
            }
            switch (kind)
            {
                case AresKind.Air: Take(book.aircraft); break;
                case AresKind.Ground: Take(book.vehicles); break;
                case AresKind.Naval: Take(book.ships); break;
                case AresKind.Structure: Take(book.buildings); break;
            }
            list.Sort((a, b) => string.Compare(a.unitName, b.unitName, StringComparison.OrdinalIgnoreCase));
        }
        catalogs[kind] = list;
        return list;
    }

    private List<AllEntry> AllCatalog()
    {
        if (allCatalog != null && catalogs.Count > 0) return allCatalog;
        var entries = new List<AllEntry>(64);
        foreach (AresKind kind in new[] { AresKind.Air, AresKind.Ground, AresKind.Naval, AresKind.Structure })
        {
            List<UnitDefinition> list = Catalog(kind);
            for (int i = 0; i < list.Count; i++)
            {
                UnitDefinition def = list[i];
                entries.Add(new AllEntry(kind, i, (def.unitName ?? def.jsonKey ?? "?").ToUpperInvariant(), def.jsonKey ?? ""));
            }
        }
        for (int i = 0; i < AresMath.Kits.Length; i++)
            entries.Add(new AllEntry(AresKind.Kit, i, AresMath.Kits[i].Name, AresMath.Kits[i].Blurb));
        entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        allCatalog = entries;
        return allCatalog;
    }

    public AresKind SelectedKind => AllKinds ? ItemKind(Item) : Kind;

    public AresKind ItemKind(int index)
    {
        if (!AllKinds) return Kind;
        List<AllEntry> all = AllCatalog();
        return index >= 0 && index < all.Count ? all[index].Kind : AresKind.Ground;
    }

    public int ItemCount => AllKinds ? AllCatalog().Count : Kind == AresKind.Kit ? AresMath.Kits.Length : Catalog(Kind).Count;

    public string ItemName(int index)
    {
        if (AllKinds)
        {
            List<AllEntry> all = AllCatalog();
            return index >= 0 && index < all.Count ? all[index].Name : "";
        }
        if (Kind == AresKind.Kit) return index >= 0 && index < AresMath.Kits.Length ? AresMath.Kits[index].Name : "";
        List<UnitDefinition> list = Catalog(Kind);
        return index >= 0 && index < list.Count ? (list[index].unitName ?? list[index].jsonKey ?? "?").ToUpperInvariant() : "";
    }

    public string ItemDetail(int index)
    {
        if (AllKinds)
        {
            List<AllEntry> all = AllCatalog();
            return index >= 0 && index < all.Count ? all[index].Detail : "";
        }
        if (Kind == AresKind.Kit) return index >= 0 && index < AresMath.Kits.Length ? AresMath.Kits[index].Blurb : "";
        List<UnitDefinition> list = Catalog(Kind);
        return index >= 0 && index < list.Count ? list[index].jsonKey ?? "" : "";
    }

    public bool Placing => Armed && PickLabel == PickPlace;
    private float confirmClearUntil;
    public bool ConfirmingClear => Time.unscaledTime < confirmClearUntil;

    public string EnsureArmedPlace()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (Item < 0 || Item >= ItemCount) return Say("Select a unit or kit first.");
        if (SideHq(Side) == null) return Say("Select an available side.");
        return Arm(PickPlace, ItemName(Item) + " · Right-click to place, right-drag to face. Esc stops placement.",
            true, (at, heading) => PlaceAt(at, heading));
    }

    public string TogglePlace()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (Placing)
        {
            Disarm();
            return Say("Placement stopped.");
        }
        return EnsureArmedPlace();
    }

    public string PlaceAt(GlobalPosition at, float heading)
    {
        if (!Host(out string refusal)) return Say(refusal);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        FactionHQ hq = SideHq(Side);
        if (spawner == null) return Say("No spawner in this scene.");
        if (hq == null) return Say("This mission has no " + SideName(Side) + " side.");
        if (!Chosen(out AresKind targetKind, out int targetItem)) return Say("Pick a unit first.");
        var batch = new List<Unit>();
        string problem = null;
        var slots = new List<Vector3>();
        Slots(heading, slots);
        if (targetKind == AresKind.Kit)
        {
            AresKit kit = AresMath.Kits[targetItem];
            int missing = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                UnitDefinition definition = ResolveKitMember(kit.Members[i], kit.Naval);
                if (definition == null) { missing++; continue; }
                problem = SpawnOne(spawner, definition, at + slots[i], heading, hq, batch) ?? problem;
            }
            if (missing > 0) problem = missing + (missing == 1 ? " kit member is" : " kit members are") + " not in this game build.";
            if (batch.Count > 0) RecordRecent(targetKind, targetItem, kit.Name);
            return Finish(batch, kit.Name, problem);
        }
        UnitDefinition chosen = Catalog(targetKind)[targetItem];
        foreach (Vector3 slot in slots) problem = SpawnOne(spawner, chosen, at + slot, heading, hq, batch) ?? problem;
        string unitLabel = (chosen.unitName ?? chosen.jsonKey ?? "unit").ToUpperInvariant();
        if (batch.Count > 0) RecordRecent(targetKind, targetItem, unitLabel);
        return Finish(batch, unitLabel + (count > 1 ? " x" + count : ""), problem);
    }

    private bool Chosen(out AresKind kind, out int item)
    {
        kind = SelectedKind;
        item = Item;
        if (AllKinds)
        {
            List<AllEntry> all = AllCatalog();
            if (Item < 0 || Item >= all.Count) return false;
            item = all[Item].Index;
        }
        return item >= 0 && item < (kind == AresKind.Kit ? AresMath.Kits.Length : Catalog(kind).Count);
    }

    // Where each unit of one placement stands, relative to the click. The editor draws its preview from this too.
    internal void Slots(float heading, List<Vector3> into)
    {
        into.Clear();
        if (!Chosen(out AresKind kind, out int item)) return;
        int members = kind == AresKind.Kit ? AresMath.Kits[item].Members.Length : count;
        for (int i = 0; i < members; i++)
        {
            float right, forward;
            if (kind == AresKind.Kit) { right = AresMath.Kits[item].Members[i].X; forward = AresMath.Kits[item].Members[i].Z; }
            else AresMath.Slot(i, count, AresMath.Spacing(kind) * AresMath.SpacingScale(SpacingPreset), Formation, out right, out forward);
            AresMath.Rotate(right, forward, heading, out float x, out float z);
            into.Add(new Vector3(x, 0f, z));
        }
    }

    private string Finish(List<Unit> batch, string what, string problem)
    {
        if (batch.Count == 0) return Say("Nothing spawned" + (problem != null ? ": " + problem : "."));
        Keep(batch);
        log?.LogInfo("[Ares] spawned " + what + " for " + SideName(Side) + " (" + batch.Count + " units).");
        return Say("SPAWNED " + what + " FOR " + SideName(Side) + (problem != null ? " · " + problem : ""));
    }

    private void Keep(List<Unit> batch)
    {
        confirmClearUntil = 0f;
        foreach (Unit unit in batch) TrackForLocal(unit);
        batches.Add(batch);
        if (batches.Count <= MaxBatches) return;
        batches.RemoveAt(0);
        foreach (Edit edit in edits) edit.Batches--;
    }

    private UnitDefinition ResolveKitMember(AresKitMember member, bool naval)
    {
        AresKind[] kinds = naval ? new[] { AresKind.Naval } : new[] { AresKind.Ground, AresKind.Structure };
        foreach (AresKind kind in kinds)
            foreach (UnitDefinition definition in Catalog(kind))
                if (string.Equals(definition.jsonKey, member.Key, StringComparison.OrdinalIgnoreCase)) return definition;
        foreach (AresKind kind in kinds)
            foreach (UnitDefinition definition in Catalog(kind))
                if (Holds(definition.jsonKey, member.Keyword) || Holds(definition.unitName, member.Keyword)) return definition;
        return null;
    }

    private static bool Holds(string text, string keyword) =>
        !string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(keyword) && text.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    private string SpawnOne(Spawner spawner, UnitDefinition definition, GlobalPosition at, float heading, FactionHQ hq, List<Unit> into, Copied? copy = null)
    {
        Vector3 ground = Ground(at, out bool water);
        Quaternion rotation = Quaternion.Euler(0f, heading, 0f);
        string name = "ARES:" + (definition.jsonKey ?? "unit") + ":" + Guid.NewGuid().ToString("N").Substring(0, 8);
        Unit unit;
        switch (definition)
        {
            case AircraftDefinition aircraft:
                bool parked = copy.HasValue ? copy.Value.Parked : SpawnParked;
                if (parked && water) return "a parked aircraft needs land";
                float y = parked ? ground.y + definition.spawnOffset.y
                    : Mathf.Max(ground.y + (copy.HasValue ? copy.Value.Height : altitude), Datum.LocalSeaY + 150f);
                unit = SpawnAircraft(spawner, aircraft, new Vector3(ground.x, y, ground.z), rotation, hq, name, null,
                    parked ? Vector3.zero : (Vector3?)null, copy?.Loadout);
                break;
            case ShipDefinition _:
                if (!water) return "ships need open water";
                // spawnOffset is the height a ship rides at. Lower, it pops up; the landing craft's air cushion never lifts, so it rears up and counts as sunk.
                unit = spawner.SpawnShip(definition.unitPrefab, new Vector3(ground.x, Datum.LocalSeaY + definition.spawnOffset.y, ground.z).ToGlobalPosition(), rotation, hq, name, 1f, true);
                // SpawnShip moves only the transform: unsynced, the next frame pulls the ship back to its body, still at the local origin.
                Physics.SyncTransforms();
                break;
            case BuildingDefinition _:
                if (water) return "buildings need land";
                unit = spawner.SpawnBuilding(definition.unitPrefab, ground.ToGlobalPosition(), rotation, hq, null, name, false, null);
                break;
            case VehicleDefinition _:
                if (water) return "ground units need land";
                Vector3 placed = GroundPlacement.Usable(definition) && GroundPlacement.TryPlace(definition, ground, rotation, out Vector3 free) ? free : ground;
                unit = spawner.SpawnVehicle(definition.unitPrefab, placed.ToGlobalPosition(), rotation, Vector3.zero, hq, name, 1f, true, null);
                break;
            default:
                return "that kind cannot be spawned";
        }
        if (unit == null) return "the game refused the spawn";
        if (copy.HasValue)
        {
            if (copy.Value.Skill >= 0f) PutSkill(unit, copy.Value.Skill);
        }
        else PutSkill(unit, spawnSkill);
        if (SpawnInvulnerable) AresCheats.SetInvulnerable(unit, true);
        into.Add(unit);
        return null;
    }

    private Aircraft SpawnAircraft(Spawner spawner, AircraftDefinition definition, Vector3 position, Quaternion rotation, FactionHQ hq,
        string name, NuclearOption.Networking.Player player, Vector3? velocity = null, Loadout loadout = null, float fuel = -1f)
    {
        if (loadout == null)
        {
            MissionUnitOps.DefaultLoadout(definition, out loadout, out float standardFuel);
            if (fuel < 0f) fuel = standardFuel;
        }
        if (fuel < 0f) fuel = 1f;
        Vector3 speed = velocity ?? rotation * Vector3.forward * MissionUnitOps.CruiseSpeed(definition);
        Aircraft aircraft = spawner.SpawnAircraft(player, definition.unitPrefab, loadout, fuel, default, position.ToGlobalPosition(), rotation,
            speed, null, hq, name, 0.75f, 0.75f);
        // Without speed it stands on the ground: the game's own taxi state is the right one there.
        if (aircraft != null && player == null && speed != Vector3.zero) MissionUnitOps.WakeAi(aircraft);
        return aircraft;
    }

    public string Undo()
    {
        if (!Host(out string refusal)) return Say(refusal);
        confirmClearUntil = 0f;
        // A whole batch can have disappeared while the host was away from the map.
        while (batches.Count > 0 || edits.Count > 0)
        {
            if (edits.Count > 0 && edits[edits.Count - 1].Batches >= batches.Count)
            {
                Edit edit = edits[edits.Count - 1];
                edits.RemoveAt(edits.Count - 1);
                string problem = null;
                int back = Revert(edit, ref problem);
                if (back == 0 && problem == null) continue;   // everything it touched is gone since
                return Say(Tally(back, edit.Moved.Count > 0 ? "MOVED BACK" : "RESTORED", problem));
            }
            List<Unit> last = batches[batches.Count - 1];
            batches.RemoveAt(batches.Count - 1);
            int n = 0;
            foreach (Unit unit in last)
                if (unit != null) { Remove(unit); n++; }
            if (n > 0) return Say("Undid last placement · " + n + (n == 1 ? " unit removed." : " units removed."));
        }
        return Say("Nothing to undo.");
    }

    public string RequestClear()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!ConfirmingClear)
        {
            int total = Spawned;
            if (total == 0) return Say("Nothing to clear.");
            Disarm();
            confirmClearUntil = Time.unscaledTime + 4f;
            return Say("Remove all " + total + " placed? Confirm within 4 seconds or press Esc.");
        }
        confirmClearUntil = 0f;
        int n = 0;
        foreach (List<Unit> batch in batches)
            foreach (Unit unit in batch)
                if (unit != null) { Remove(unit); n++; }
        batches.Clear();
        edits.Clear();
        return Say("Cleared " + n + (n == 1 ? " ARES unit." : " ARES units."));
    }

    private static void TrackForLocal(Unit unit)
    {
        if (unit == null || unit.disabled || !GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player.HQ == null) return;
        MissionUnitOps.FeedTracking(player.HQ, unit);
    }

    private void TrackSpawned()
    {
        foreach (List<Unit> batch in batches)
            foreach (Unit unit in batch) TrackForLocal(unit);
    }

    internal static readonly string[] SideLabels = { "BDF", "PALA", "PMC", "PIRATES" };
    internal static string SideName(int side) => side >= 0 && side < SideLabels.Length ? SideLabels[side] : "?";
}
