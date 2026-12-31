using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

// A pilot out of the plane: the seated suit until the seat falls away, then the standing one. That body has arms of real length, so
// the arm joints of the game's skeleton move to where it was modelled, and the game's animation goes on turning them; on the ground
// the arms it holds out are brought back to the sides and the bent wrists straightened.
internal sealed class PilotOnFoot : MonoBehaviour
{
    private static readonly string[] ArmNames = { "upperarm_L", "forearm_L", "hand_L", "upperarm_R", "forearm_R", "hand_R" };
    private readonly List<(Transform joint, Vector3 game, Vector3 real)> moved = new List<(Transform, Vector3, Vector3)>(6);
    private readonly Transform[] arms = new Transform[6];
    private PilotDismounted pilot;
    private SkinnedMeshRenderer body;
    private Mesh worn;
    private int look;
    private bool standing;

    internal void Init(PilotDismounted owner, SkinnedMeshRenderer renderer, int wears)
    {
        pilot = owner;
        body = renderer;
        look = wears;
    }

    // Each PC decides from its own copy of the pilot, so joined players see the same without a message.
    private void LateUpdate()
    {
        if (pilot == null) { Destroy(this); return; }
        if (!standing)
        {
            if (pilot.NetworkseatDetachedNetwork || pilot.animationState == PilotDismounted.PilotState.dead) Stand();
            return;
        }
        if (body == null || body.sharedMesh != worn)    // the art was released: give the game its skeleton back
        {
            foreach (var (joint, game, _) in moved) joint.localPosition = game;
            Destroy(this);
            return;
        }
        foreach (var (joint, _, real) in moved) joint.localPosition = real;
        if (pilot.animationState == PilotDismounted.PilotState.landing) Hang();
    }

    private void Hang()
    {
        Transform frame = pilot.transform;
        float reach = Mathf.Lerp(PilotStance.Reach, 180f, pilot.speed * 2f - .5f);    // as the game blends its run over standing
        for (int i = 0; i < arms.Length; i += 3)
        {
            Transform shoulder = arms[i], elbow = arms[i + 1], hand = arms[i + 2];
            if (shoulder == null || elbow == null || hand == null) continue;
            float side = i == 0 ? -1f : 1f;
            Vector3 upper = elbow.position - shoulder.position, fore = hand.position - elbow.position;    // both as animated
            Turn(shoulder, upper, Hung(frame, side, upper, reach));
            Turn(elbow, hand.position - elbow.position, Hung(frame, side, fore, reach));    // by the trunk, not carried in by the upper arm
            Turn(hand, hand.up, Vector3.RotateTowards(hand.position - elbow.position, hand.up, PilotStance.Wrist * Mathf.Deg2Rad, 0f));
        }
    }

    private static Vector3 Hung(Transform frame, float side, Vector3 limb, float reach)
    {
        var (o, d, a) = PilotStance.Hang(Vector3.Dot(limb, frame.right) * side, -Vector3.Dot(limb, frame.up), Vector3.Dot(limb, frame.forward), PilotStance.Splay, reach);
        return frame.right * (o * side) - frame.up * d + frame.forward * a;
    }

    private static void Turn(Transform joint, Vector3 from, Vector3 to) => joint.rotation = Quaternion.FromToRotation(from, to) * joint.rotation;

    private void Stand()
    {
        Mesh seated = body != null ? body.sharedMesh : null;
        if (seated == null || !PilotOutfit.Stand(body, look)) { Destroy(this); return; }
        worn = body.sharedMesh;
        standing = true;
        // The joints the two bind poses disagree on, in their parents' own units.
        Matrix4x4[] was = seated.bindposes, now = worn.bindposes;
        Transform[] bones = body.bones;
        for (int i = 0; i < bones.Length && i < was.Length && i < now.Length; i++)
        {
            int arm = Array.IndexOf(ArmNames, bones[i].name);
            if (arm >= 0) arms[arm] = bones[i];
            int parent = Array.IndexOf(bones, bones[i].parent);
            if (parent < 0) continue;
            Vector3 game = (was[parent] * was[i].inverse).GetColumn(3);
            Vector3 real = (now[parent] * now[i].inverse).GetColumn(3);
            if ((real - game).sqrMagnitude > 1e-4f * game.sqrMagnitude) moved.Add((bones[i], bones[i].localPosition, real));
        }
    }
}
