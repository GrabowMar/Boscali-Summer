using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The Palaglider pilot's sixteen bones. They lie side by side, not in a chain, so each is put where it belongs in the frame of
// whatever carries the pilot: the trike, or the jumper. A turn is what the bone does away from standing upright at rest.
internal sealed class PilotSkeleton
{
    internal const float Scale = 100f; // the body's mesh is in hundredths of a metre
    internal const int Pelvis = 0, Head = 3, UpperArm = 4, Thigh = 10; // chest and neck between the first two, left arm, right arm, then a leg each

    internal readonly Vector3[] Rest; // where each joint is when standing, from the pelvis
    private readonly Quaternion[] restTurn;
    private readonly Transform[] bones;

    internal PilotSkeleton(SkinnedMeshRenderer body)
    {
        bones = body.bones;
        Matrix4x4[] bind = body.sharedMesh.bindposes;
        Quaternion stand = Quaternion.Euler(-90f, 0f, 0f); // from the mesh's axes (x right, z up) to the game's
        Rest = new Vector3[bind.Length];
        restTurn = new Quaternion[bind.Length];
        for (int i = 0; i < bind.Length; i++)
        {
            Matrix4x4 bone = bind[i].inverse;
            Rest[i] = stand * bone.GetColumn(3) * Scale;
            restTurn[i] = stand * Quaternion.LookRotation(bone.GetColumn(2), bone.GetColumn(1));
        }
    }

    internal Vector3 At(int bone) => bones[bone].localPosition;

    internal float Length(int bone) => Vector3.Distance(Rest[bone], Rest[bone + 1]);

    internal void Bone(int i, Quaternion turn, Vector3 at) => bones[i].SetLocalPositionAndRotation(at, turn * restTurn[i]);

    // Pelvis to head in one piece.
    internal void Trunk(Vector3 pelvis, Quaternion torso)
    {
        for (int i = Pelvis; i <= Head; i++) Bone(i, torso, pelvis + torso * Rest[i]);
    }

    // Two bones and what hangs on them, bent towards the pole. Half of the hand's twist goes into the forearm.
    internal Vector3 Limb(int first, Quaternion torso, Vector3 root, Vector3 target, Vector3 pole, Quaternion end, bool twist)
    {
        Vector3 upper = Rest[first + 1] - Rest[first], lower = Rest[first + 2] - Rest[first + 1];
        Vector3 joint = Hx42CouchMath.Elbow(root, target, upper.magnitude, lower.magnitude, pole, out Vector3 tip);
        Quaternion a = Quaternion.FromToRotation(torso * upper, joint - root) * torso;
        Quaternion b = Quaternion.FromToRotation(a * lower, tip - joint) * a;
        if (twist)
        {
            Vector3 axis = (tip - joint).normalized;
            float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(b * restTurn[first + 2] * Vector3.forward, axis), Vector3.ProjectOnPlane(end * Vector3.forward, axis), axis);
            a = Quaternion.AngleAxis(Mathf.Clamp(turn * .15f, -25f, 25f), (joint - root).normalized) * a;
            b = Quaternion.AngleAxis(turn * .55f, axis) * b;
        }
        Bone(first, a, root);
        Bone(first + 1, b, joint);
        bones[first + 2].SetLocalPositionAndRotation(tip, end);
        return joint;
    }
}
