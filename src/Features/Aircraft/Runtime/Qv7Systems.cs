using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What one sees move on the QV-7 beyond the game's own parts: the legs with their struts and feet, the propellers and the seeker in the nose.</summary>
internal sealed class Qv7Systems : MonoBehaviour
{
    private const float FootSlideM = .736f;     // the model's own numbers (build_qv7.py): slide, and the turns of leg and pad
    private const float PadTurnDeg = 52f;
    private const float LegTurnUprightDeg = 137.95f, LegTurnSideDeg = 137.34f;
    private const float SeekerRate = 120f, SeekerLimit = 70f, PropRpmScale = 6600f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Turbofan turbine;
    [SerializeField] private LandingGear[] feet;
    [SerializeField] private Transform[] legs, slides, pads, struts, props; // struts: pairs that look at each other
    [SerializeField] private Vector3[] axes, ways;                         // how a leg turns in, which way its foot slides; in the leg's frame
    [SerializeField] private float[] turns;
    [SerializeField] private Transform seeker;

    private Vector3[] rests;
    private float spin, shown = -1f;

    internal void Bind(Aircraft owner, Transform tail, Dictionary<string, Transform> nodes, Turbofan engine, LandingGear[] gears)
    {
        aircraft = owner;
        turbine = engine;
        feet = gears;
        Quaternion level = owner.transform.rotation;
        Transform Frame(Transform art, Transform parent)
        {
            Transform frame = Qv7Template.Pivot(art.name + "_Frame", parent, art.position, level);
            art.SetParent(frame, true);
            return frame;
        }

        int n = Qv7Domain.Legs.Length;
        (legs, slides, pads, axes, ways, turns) = (new Transform[n], new Transform[n], new Transform[n], new Vector3[n], new Vector3[n], new float[n]);
        struts = new Transform[2 * n];
        float splay = Qv7Domain.SplayDeg * Mathf.Deg2Rad;
        for (int i = 0; i < n; i++)
        {
            string name = "LG_" + Qv7Domain.Legs[i];
            Vector3 side = i == 0 ? Vector3.up : i == 1 ? Vector3.down : i == 2 ? Vector3.left : Vector3.right;
            Vector3 along = side * Mathf.Sin(splay) + Vector3.back * Mathf.Cos(splay);
            axes[i] = Vector3.Cross(along, Vector3.forward).normalized; // from where the leg stands up into the hull
            ways[i] = -along * FootSlideM;
            turns[i] = i < 2 ? LegTurnUprightDeg : LegTurnSideDeg;
            Transform rod = nodes[name + "_Rod"], strut = nodes[name + "_Strut"];
            Vector3 low = rod.position, high = strut.position;
            legs[i] = Frame(nodes[name], tail);
            slides[i] = Frame(nodes[name + "_Foot"], legs[i]);
            pads[i] = Frame(nodes[name + "_Pad"], slides[i]);
            struts[2 * i] = Vx77Template.Aim(strut, low);
            struts[2 * i + 1] = Vx77Template.Aim(rod, high);
        }

        // Turned about the aircraft's own axes, whatever way the art's node looks.
        Transform Turning(Transform art) => Frame(art, Qv7Template.Pivot(art.name + "_Basis", art.parent, art.position, level));
        props = System.Array.ConvertAll(Qv7Domain.Corners, corner => Turning(nodes["PropHub" + corner]));
        seeker = Turning(nodes["NoseTurret"]);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        ShowLegs();
        float rpm = turbine != null && !turbine.part.IsDetached() ? turbine.GetRPMRatio() : 0f;
        spin = Mathf.Repeat(spin + PropRpmScale * rpm * dt, 360f);
        for (int i = 0; i < props.Length; i++)
            if (props[i] != null) props[i].localRotation = Quaternion.AngleAxis(Qv7Domain.SpinSense(i) * spin, Vector3.forward);
        TurnSeeker(dt);
    }

    private void ShowLegs()
    {
        float fold = 0f;
        int count = 0;
        foreach (LandingGear foot in feet)
        {
            if (foot == null) continue;
            fold += foot.foldAmount;
            count++;
        }
        fold = count > 0 ? fold / count : 1f;
        if (Mathf.Approximately(fold, shown)) return;
        shown = fold;
        (float slide, float turn) = Qv7Domain.LegPose(fold);
        for (int i = 0; i < legs.Length; i++)
        {
            if (legs[i] == null) continue;
            legs[i].localRotation = Quaternion.AngleAxis(turns[i] * turn, axes[i]);
            slides[i].localPosition = Rest(i) + ways[i] * slide;
            pads[i].localRotation = Quaternion.AngleAxis(-PadTurnDeg * slide, axes[i]);
        }
        Vector3 up = aircraft.transform.up;
        for (int i = 0; i < struts.Length; i += 2)
        {
            if (struts[i] == null || struts[i + 1] == null) continue;
            struts[i].LookAt(struts[i + 1], up);
            struts[i + 1].LookAt(struts[i], up);
        }
    }

    private Vector3 Rest(int leg)
    {
        rests ??= System.Array.ConvertAll(slides, s => s.localPosition);
        return rests[leg];
    }

    private void TurnSeeker(float dt)
    {
        if (seeker == null) return;
        Vector3 ahead = Vector3.forward;
        if (aircraft.weaponManager != null)
        {
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets != null && targets.Count > 0 && targets[0] != null)
                ahead = seeker.parent.InverseTransformPoint(targets[0].transform.position) - seeker.localPosition;
        }
        if (Vector3.Angle(ahead, Vector3.forward) > SeekerLimit) ahead = Vector3.forward;
        seeker.localRotation = Quaternion.RotateTowards(seeker.localRotation, Quaternion.LookRotation(ahead, Vector3.up), SeekerRate * dt);
    }
}
