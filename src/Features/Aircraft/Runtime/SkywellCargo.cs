using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The SW-02 SKYWELL kit as cargo: two mated 463L pallets loaded into a C-75 hold through the game's cargo manager, where
// they share the floor and the mass limit with vehicles. The pallet never drops: at deploy it rolls aft on the floor
// rollers to the ramp and the tender leaves over it.
internal static class SkywellCargo
{
    internal const string UnitKey = AircraftCapabilityState.Skywell.PalletKey;
    internal const string ArtName = "SkywellPallet";
    // 8 t of JP-8 in the forward pallet's tank, plus about 4 t of tender, cradle, winch and six spare rounds.
    // shortcut: the pallet stays 12 t as its fuel goes out, move mass with SkywellService.FuelKg if a C-75's trim should feel it.
    internal const float MassKg = 12000f;
    // Tie-down clearance around the measured kit.
    private const float Clearance = 0.1f;
    // Where the kit sat as a C-75 store (hold frame): its deck and roll-off end at the ramp hinge. The pallet rolls here.
    private const float LaunchZ = -1.5f;

    internal static UnitDefinition Definition { get; private set; }
    private static GameObject holder, art;
    private static Vector3 artShift;

    // Where the kit art sits on a loaded pallet (CarriedUnit frame): its drawn bottom on the floor, centred.
    internal static Vector3 ArtShift => artShift;

    internal static bool Carries(Aircraft a) => a != null && Carries(a.definition);

    internal static bool Carries(UnitDefinition d) => d != null && d.jsonKey == AircraftCapabilityState.Skywell.CarrierKey;

    // Lookup only: cargo loads name their units by key, so the pallet takes no network index.
    internal static void Register(Encyclopedia e)
    {
        if (!ContentPack.Present || e == null) return;
        if (Definition == null) Definition = Build(e);
        if (Definition != null) Encyclopedia.Lookup[UnitKey] = Definition;
    }

    private static UnitDefinition Build(Encyclopedia e)
    {
        WeaponMount donor = e.weaponMounts.Find(m => m != null && m.jsonKey == Cb43Domain.SkywellDonorMountKey);
        if (donor == null || donor.prefab == null)
        {
            ModLog.WarnOnce("SkywellCargo.Donor", "the SKYWELL kit art (" + Cb43Domain.SkywellDonorMountKey + ") is missing; no C-75 can carry the kit");
            return null;
        }
        holder = new GameObject("SkywellCargoHolder");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        art = Object.Instantiate(donor.prefab, holder.transform, false);
        art.name = ArtName;
        // Art only: the kit's service runs in SkywellService, and a rolling pallet must not collide with its own hold.
        foreach (Weapon w in art.GetComponentsInChildren<Weapon>(true)) Object.DestroyImmediate(w);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

        Bounds b = MeshBounds(art.transform);
        artShift = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        var def = ScriptableObject.CreateInstance<UnitDefinition>();
        def.name = def.jsonKey = UnitKey;
        def.unitName = "SW-02 Skywell Tanker Kit";
        def.code = "SKYWELL";
        def.width = b.size.x + Clearance;
        def.length = b.size.z + Clearance;
        def.height = b.size.y + Clearance;
        def.mass = MassKg;
        def.hideFlags = HideFlags.DontUnloadUnusedAsset;
        // CarriedUnit copies a prefab's renderers flat; the rigged kit goes in whole instead (Dress).
        def.unitPrefab = new GameObject("SkywellPalletUnit");
        def.unitPrefab.transform.SetParent(holder.transform, false);
        Plugin.Logger?.LogInfo($"[SKYWELL] pallet {def.width:0.00} x {def.length:0.00} x {def.height:0.00} m, {MassKg / 1000f:0} t");
        return def;
    }

    // The kit's drawn meshes in the art root's frame (renderer bounds read zero under an inactive holder).
    private static Bounds MeshBounds(Transform root)
    {
        var b = new Bounds();
        bool any = false;
        Matrix4x4 toRoot = root.worldToLocalMatrix;
        foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null || !Drawn(f, root)) continue;
            Bounds m = f.sharedMesh.bounds;
            Matrix4x4 k = toRoot * f.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = k.MultiplyPoint3x4(m.center + Vector3.Scale(m.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)));
                if (any) b.Encapsulate(corner);
                else b = new Bounds(corner, Vector3.zero);
                any = true;
            }
        }
        return b;
    }

    // What CarriedUnit itself draws: enabled renderers on active objects, never the game's LOD proxy.
    private static bool Drawn(MeshFilter f, Transform root)
    {
        // Registered before the menu preloads GameAssets: GameAssets.i would log an error per mesh.
        GameAssets assets = GameAccess.GameAssetsOrNull;
        if (!f.TryGetComponent(out MeshRenderer r) || !r.enabled || r.sharedMaterial == null ||
            (assets != null && r.sharedMaterial == assets.LoDMat)) return false;
        for (Transform t = f.transform; t != null && t != root; t = t.parent)
            if (!t.gameObject.activeSelf) return false;
        return true;
    }

    // Every peer spawns cargo from the loadout, so every peer dresses the pallet.
    internal static void Dress(CarriedUnit unit, UnitDefinition definition)
    {
        if (definition == null || definition != Definition || art == null || unit == null) return;
        GameObject kit = Object.Instantiate(art, unit.transform, false);
        kit.name = ArtName;
        kit.transform.localPosition = artShift;
    }

    internal static CarriedUnit Pallet(UnitCargo hold)
    {
        if (hold == null || hold.carriedUnits == null || Definition == null) return null;
        foreach (CarriedUnit u in hold.carriedUnits)
            if (u != null && u.definition == Definition) return u;
        return null;
    }

    // How far aft the pallet rolls at deploy (hold frame).
    internal static float Roll(CarriedUnit pallet) =>
        pallet == null ? 0f : SkywellPallet.Roll(pallet.transform.localPosition.z + artShift.z, LaunchZ);

    // Other cargo aft of the pallet in its lane: the pallet cannot roll to the ramp until it is dropped.
    internal static bool RampBlocked(Aircraft a)
    {
        SkywellBoard.KitStation(a, out UnitCargo hold);
        CarriedUnit pallet = Pallet(hold);
        if (pallet == null) return false;
        Vector3 p = pallet.transform.localPosition;
        foreach (CarriedUnit u in hold.carriedUnits)
        {
            if (u == null || u == pallet || u.definition == null) continue;
            Vector3 o = u.transform.localPosition;
            if (SkywellPallet.Blocks(p.x, p.z, Definition.width, o.x, o.z, u.definition.width)) return true;
        }
        return false;
    }

    // Drops skip the pallet: the rearmost other load goes first (UnitCargo.TryGetNextCarriedUnit).
    internal static void SkipPallet(UnitCargo hold, ref CarriedUnit next, ref bool found)
    {
        if (!found || next == null || Definition == null || next.definition != Definition) return;
        next = null;
        float rearmost = float.MaxValue;
        foreach (CarriedUnit u in hold.carriedUnits)
            if (u != null && u.definition != Definition && u.transform.localPosition.z < rearmost)
            {
                next = u;
                rearmost = u.transform.localPosition.z;
            }
        found = next != null;
    }

    // With only the pallet left the hold shows the kit, not the last load it dropped.
    internal static void ShowPallet(UnitCargo hold)
    {
        if (Pallet(hold) == null) return;
        CarriedUnit next = null;
        bool found = hold.TryGetNextCarriedUnit(out next);
        if (!found) hold.shownDefinition = Definition;
    }

    // Fire on the hold with the pallet: cargo drops rearmost first, never while the tether runs over the ramp; with only
    // the pallet aboard the trigger deploys or stows the tender, as on a kit store. True when the shot is taken here.
    internal static bool HoldsFire(WeaponStation station, Aircraft a, bool held)
    {
        if (!Carries(a) || station != SkywellBoard.KitStation(a, out UnitCargo hold)) return false;
        bool player = a.LocalSim && a.Player != null;
        if (SkywellBoard.Views.TryGetValue(a.persistentID.Id, out SkywellView v) && v.Active)
        {
            if (player && !held) SkywellHud.Caution("SKYWELL  TENDER OUT  ·  CARGO HELD");
            return true;
        }
        CarriedUnit next = null;
        if (hold.TryGetNextCarriedUnit(out next)) return false;
        if (player && !held) SkywellNet.RequestToggle(a);
        return true;
    }

    // The cargo manager offers the pallet only in a carrier's hold, and only one.
    private static UnitCargo listing;

    internal static void BeginListing(UnitCargo hold) => listing = hold;

    internal static void EndListing() => listing = null;

    internal static void FilterOffer(List<UnitDefinition> units)
    {
        if (Definition == null || units == null || !units.Contains(Definition)) return;
        if (listing == null || !Carries(listing.GetAircraft()) || Pallet(listing) != null) units.Remove(Definition);
    }
}
