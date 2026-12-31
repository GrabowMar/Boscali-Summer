using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Flames of the main engines and puffs of the steering jets: each jet fires when its push helps what the ship is doing.</summary>
internal sealed class SpaceshipFlames : MonoBehaviour
{
    private const float VacuumDensity = .01f; // a plume in space spreads as wide as the effect lets it

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private SpaceFlight flight;
    [SerializeField] private Transform[] bells, mouths; // flames leave along minus their forward axis
    [SerializeField] private UnitPart[] owners;         // of the bells, then of the mouths
    [SerializeField] private Vector3[] pushes, turns;   // what each mouth does to the ship, in its axes
    [SerializeField] private float bellScale, mouthScale;
    private AircraftThrustFx flames;

    internal static void Fit(Aircraft aircraft, SpaceFlight flight, Transform[] bells, Transform[] mouths, float bellScale, float mouthScale)
    {
        var fx = aircraft.gameObject.AddComponent<SpaceshipFlames>();
        fx.aircraft = aircraft;
        fx.flight = flight;
        fx.bells = bells;
        fx.mouths = mouths;
        fx.bellScale = bellScale;
        fx.mouthScale = mouthScale;
        fx.owners = new UnitPart[bells.Length + mouths.Length];
        fx.pushes = new Vector3[mouths.Length];
        fx.turns = new Vector3[mouths.Length];
        for (int i = 0; i < fx.owners.Length; i++)
            fx.owners[i] = (i < bells.Length ? bells[i] : mouths[i - bells.Length]).GetComponentInParent<UnitPart>(true);
        Transform root = aircraft.transform;
        for (int i = 0; i < mouths.Length; i++)
        {
            fx.pushes[i] = root.InverseTransformDirection(mouths[i].forward);
            fx.turns[i] = Vector3.Cross(root.InverseTransformPoint(mouths[i].position), fx.pushes[i]).normalized;
        }
    }

    private void Start()
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        AircraftThrustProfile main = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster).WithWashRing(false).WithLowIrFloor(0f);
        AircraftThrustProfile puff = main.WithPlumeEnabled(true, true, false, false);
        var specs = new AircraftThrustEmitterSpec[owners.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            specs[i] = i < bells.Length
                ? AircraftThrustEmitterSpec.Create(bells[i], main, i, bellScale)
                : AircraftThrustEmitterSpec.Create(mouths[i - bells.Length], puff, i, mouthScale);
            specs[i].NoTurbulence = true;
        }
        flames = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
    }

    private void LateUpdate()
    {
        if (flames == null) return;
        for (int i = 0; i < owners.Length; i++)
        {
            float burn = 0f;
            if (owners[i] != null && !owners[i].IsDetached())
                burn = i < bells.Length ? flight.MainShare : Mathf.Clamp01(Ask(i - bells.Length));
            flames.SetGroup(i, new AircraftThrustInput(burn, burn, burn, VacuumDensity, 1f, burn > .02f ? 1f : 0f, burn <= .02f));
        }
    }

    private float Ask(int i)
    {
        float ask = Vector3.Dot(flight.JetPush, pushes[i]) * .25f + Vector3.Dot(flight.JetTurn, turns[i]);
        return ask < .12f ? 0f : ask; // a valve is open or shut
    }
}
