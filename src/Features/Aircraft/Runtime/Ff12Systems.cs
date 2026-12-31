using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What moves on the Lance beyond the game's own parts: the turrets' art follows the guns, the radiators fold in when missiles
/// come, and what lies in the cells is pushed out sideways.</summary>
internal sealed class Ff12Systems : MonoBehaviour, ICockpitGlassFeed
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] mounts, yaws, raises, radiators; // turrets: top, bottom
    [SerializeField] private BayDoor[] cells;
    [SerializeField] private Transform throttle;
    [SerializeField] private Quaternion throttleRest;

    private readonly Turret[] turrets = new Turret[2];
    private ControlInputs inputs;
    private float folded, nextSlow;

    internal void Bind(Aircraft owner, Transform[] turretMounts, BayDoor[] lids, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        mounts = turretMounts;
        cells = lids;
        yaws = new Transform[2];
        raises = new Transform[2];
        for (int i = 0; i < 2; i++)
        {
            Transform turret = nodes[i == 0 ? "Turret_T" : "Turret_B"], guns = nodes[i == 0 ? "Guns_T" : "Guns_B"];
            yaws[i] = Fs76Template.Pivot("Yaw", mounts[i], turret.position, mounts[i].rotation);
            raises[i] = Fs76Template.Pivot("Raise", yaws[i], guns.position, mounts[i].rotation);
            turret.SetParent(yaws[i], true);
            guns.SetParent(raises[i], true);
        }
        radiators = new Transform[4];
        for (int i = 0; i < radiators.Length; i++) radiators[i] = Jf45Template.Seat(nodes["RadOut_" + (i + 1)]);
        throttle = nodes["Throttle"];
        throttleRest = throttle.localRotation;
    }

    private void Awake() => inputs = aircraft.GetInputs();

    private void LateUpdate()
    {
        if (Time.time >= nextSlow) Slow();
        for (int i = 0; i < 2; i++) Vx77Systems.Follow(turrets[i], yaws[i], raises[i], 1f);
        folded = Mathf.MoveTowards(folded, Sf92Systems.Threatened(aircraft) ? 1f : 0f, Time.deltaTime / Ff12Domain.RadFoldSec);
        foreach (Transform leaf in radiators) Sf92Systems.Turn(leaf, Ff12Domain.RadFoldDeg * Mathf.SmoothStep(0f, 1f, folded));
        if (throttle != null) throttle.localRotation = throttleRest * Quaternion.Euler(Mathf.Lerp(-12f, 16f, inputs.throttle), 0f, 0f);
    }

    // The turrets once they exist, and the way out for every missile that was put into a cell: the game's stores drop down or run ahead.
    private void Slow()
    {
        nextSlow = Time.time + .5f;
        for (int i = 0; i < 2; i++)
            if (turrets[i] == null && mounts[i] != null) turrets[i] = mounts[i].GetComponentInChildren<Turret>();
        if (aircraft.weaponStations == null) return;
        foreach (WeaponStation station in aircraft.weaponStations)
        {
            if (station?.Weapons == null) continue;
            foreach (Weapon weapon in station.Weapons)
            {
                if (!(weapon is MountedMissile missile) || missile.railSpeed == Ff12Domain.CellRailMs) continue;
                missile.railDirection = MountedMissile.RailDirection.Forward;
                missile.railLength = Ff12Domain.CellRailM;
                missile.railSpeed = Ff12Domain.CellRailMs;
                missile.railDelay = Ff12Domain.CellRailDelaySec;
            }
        }
    }

    public void Feed(GlassData data)
    {
        int open = 0;
        foreach (BayDoor lid in cells)
            if (lid != null && lid.openAmount > .02f) open++;
        data.Row("LAUNCH CELLS", open == 0 ? "SHUT" : open + " OPEN", open == 0 ? GlassLevel.Normal : GlassLevel.Caution);
        data.Row("RADIATORS", folded > .5f ? "FOLDED" : "SPREAD", folded > .5f ? GlassLevel.Caution : GlassLevel.Normal);
    }
}
