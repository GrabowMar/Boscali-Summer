using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Three legs as the FS-83 and its drone have them: the game folds each about its hinge, this slides and turns the piston, swings the
/// brace and hides what is stowed. A component of its own, as Unity copies a plugin's plain classes empty.</summary>
internal sealed class Fs83Legs : MonoBehaviour
{
    [SerializeField] private LandingGear[] legs;            // nose, port, starboard
    [SerializeField] private Transform[] pistons, braces;
    [SerializeField] private Renderer[] art;
    [SerializeField] private Vector3[] pistonRest, axleRest;
    [SerializeField] private Quaternion[] pistonTurn, braceRest;
    [SerializeField] private float noseBrace, mainBrace, shrink, noseTurn;
    private bool hidden;

    internal Fs83Legs Bind(LandingGear[] legs, Dictionary<string, Transform> nodes, float noseBrace, float mainBrace, float shrink, float noseTurn = 0f)
    {
        this.legs = legs;
        this.noseBrace = noseBrace;
        this.mainBrace = mainBrace;
        this.shrink = shrink;
        this.noseTurn = noseTurn;
        pistons = new[] { nodes["NosePiston"], nodes["MainPiston_L"], nodes["MainPiston_R"] };
        braces = new[] { nodes["NoseBrace"], nodes["MainBrace_L"], nodes["MainBrace_R"] };
        var drawn = new List<Renderer>();
        foreach (LandingGear leg in legs)
            foreach (Renderer r in leg.gearHinge.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && !(r is ParticleSystemRenderer)) drawn.Add(r);
        foreach (Transform brace in braces) drawn.Add(brace.GetComponent<Renderer>());
        art = drawn.ToArray();
        pistonRest = Array.ConvertAll(pistons, t => t.localPosition);
        pistonTurn = Array.ConvertAll(pistons, t => t.localRotation);
        axleRest = Array.ConvertAll(legs, l => l.axle.localPosition);
        braceRest = Array.ConvertAll(braces, t => t.localRotation);
        return this;
    }

    internal void Steer(float wheelbase)
    {
        LandingGear nose = legs[0];
        if (nose != null)
            nose.steeringLock = nose.compressionDistance > 0f && nose.foldAmount <= 0f ? Fs83Domain.NoseSteerLock(nose.groundSpeed, wheelbase) : 0f;
    }

    internal void Move(bool stowed)
    {
        for (int i = 0; i < legs.Length; i++)
            if (legs[i] != null) Move(i);
        if (stowed == hidden) return;
        hidden = stowed;
        foreach (Renderer r in art)
            if (r != null) r.enabled = !stowed;
    }

    // The game moves an axle up and down a straight line and turns it to steer; the piston goes with it. Folding, a leg goes back to its
    // full length; a main one then pulls its piston in and turns the wheel flat.
    private void Move(int i)
    {
        LandingGear leg = legs[i];
        Transform piston = pistons[i], frame = leg.axle.parent;
        float fold = Mathf.Clamp01(leg.foldAmount);
        Vector3 travel = piston.parent.InverseTransformVector(frame.TransformVector(leg.axle.localPosition - axleRest[i])) * (1f - Mathf.Clamp01(fold * 6f));
        Quaternion rest = pistonTurn[i];
        braces[i].localRotation = braceRest[i] * Quaternion.AngleAxis(-(i == 0 ? noseBrace : mainBrace) * fold, Vector3.right);
        if (i == 0)
        {
            piston.localPosition = pistonRest[i] + travel;
            Quaternion steer = frame.rotation * Quaternion.Euler(0f, leg.axle.localEulerAngles.y, 0f) * Quaternion.Inverse(frame.rotation);
            piston.localRotation = Quaternion.Inverse(piston.parent.rotation) * steer * piston.parent.rotation * rest * Quaternion.AngleAxis(-noseTurn * fold, Vector3.right);
            return;
        }
        piston.localPosition = pistonRest[i] + travel + rest * Vector3.right * (shrink * fold);
        piston.localRotation = rest * Quaternion.AngleAxis((i == 1 ? 90f : -90f) * fold, Vector3.right);
    }
}
