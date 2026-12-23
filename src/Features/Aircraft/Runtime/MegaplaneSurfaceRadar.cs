using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The AWACS fit's second picture. The game's own radar finds only what flies; the set on the crown also puts ships and
// vehicles on the move on its side's map, as far as it can see over the horizon.
internal sealed class MegaplaneSurfaceRadar : MonoBehaviour
{
    private const float Period = 4f, MovingSpeed = 1.5f, SurfaceShare = .4f, TwiceEarth = 12742000f;
    private const int LooksPerSweep = 400, ReportsPerSweep = 24;
    [SerializeField] private Transform crown;
    [SerializeField] private GameObject array;
    private int sets = -1;
    private Aircraft aircraft;
    private float next;
    private int cursor;

    internal void Bind(Transform mount, GameObject art) => (crown, array) = (mount, art);

    private void Awake() => aircraft = GetComponent<Aircraft>();

    // The game's own set is made for a ship a quarter of this size: it works unseen, and the hull's array stands in its place.
    private void LateUpdate()
    {
        if (crown == null || crown.childCount == sets) return;
        sets = crown.childCount;
        WeaponMount fitted = aircraft.weaponManager.hardpointSets[MegaplaneStores.RadarSlot].hardpoints[0].GetMount().WeaponMount;
        bool big = sets > 0 && fitted != null && fitted.jsonKey == MegaplaneStores.BigRadar;
        array.SetActive(big);
        if (big) foreach (Renderer r in crown.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
    }

    private void FixedUpdate()
    {
        if (Time.timeSinceLevelLoad < next || crown == null) return;
        next = Time.timeSinceLevelLoad + Period;
        FactionHQ hq = aircraft.NetworkHQ;
        if (!aircraft.IsServer || aircraft.disabled || hq == null || !(aircraft.radar is Radar set) || !set.activated || set.IsJammed() ||
            !set.transform.IsChildOf(crown)) return;
        Vector3 eye = crown.position + 5f * crown.up;
        float reach = Mathf.Min(SurfaceShare * set.GetRadarRange(), Mathf.Sqrt(TwiceEarth * Mathf.Max(aircraft.GlobalPosition().y, 0f)));
        List<Unit> all = UnitRegistry.allUnits;
        int looks = Mathf.Min(all.Count, LooksPerSweep);
        for (int looked = 0, told = 0; looked < looks && told < ReportsPerSweep; looked++)
        {
            cursor = (cursor + 1) % all.Count;
            Unit unit = all[cursor];
            if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
            if (!(unit is Ship) && !(unit is GroundVehicle && unit.speed > MovingSpeed)) continue;
            Vector3 mark = unit.transform.position + 4f * Vector3.up;
            if ((mark - eye).sqrMagnitude > reach * reach ||
                Physics.Linecast(eye, mark, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) continue;
            hq.RpcUpdateTrackingInfo(unit.persistentID);
            told++;
        }
    }
}
