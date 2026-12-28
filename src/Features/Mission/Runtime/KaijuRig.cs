using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Tables of the kaiju's body: where each breakable zone sits and which mesh goes with it, the hull capsules and the zone each one
/// hands its hits to, the feet, and the poses out of the art bundle. Metres in body axes: x starboard, y up, z nose, from the
/// ground under the hips.
/// </summary>
internal static class KaijuRig
{
    internal readonly struct Zone
    {
        public readonly string Name, Bone, Mesh;
        public readonly Vector3 At;
        public readonly float Radius;

        public Zone(string name, string bone, string mesh, float x, float y, float z, float radius)
        {
            Name = name; Bone = bone; Mesh = mesh; At = new Vector3(x, y, z); Radius = radius;
        }
    }

    internal readonly struct Hull
    {
        public readonly string From, To;
        public readonly float Radius;
        public readonly int Zone;   // -1: solid clinker, nothing behind it to hurt

        public Hull(string from, string to, float radius, KaijuZone? zone = null)
        {
            From = from; To = to; Radius = radius; Zone = zone.HasValue ? (int)zone.Value : -1;
        }
    }

    internal readonly struct Leg
    {
        public readonly string Root, Mid, End;
        public readonly Vector3 Home;

        public Leg(string root, string mid, string end, float x, float z)
        {
            Root = root; Mid = mid; End = end; Home = new Vector3(x, 0f, z);
        }
    }

    // In the order of KaijuZone.
    public static readonly Zone[] Zones =
    {
        new Zone("THROAT", "neck3", "Zone_Throat", 0f, 82f, 92f, 11f),
        new Zone("FORE CHIMNEYS", "spine2", "Zone_ChimneyFore", 0f, 110f, 50f, 13f),
        new Zone("AFT CHIMNEYS", "spine1", "Zone_ChimneyAft", 0f, 95f, 14f, 12f),
        new Zone("PORT RIBS", "spine2", "Zone_ShuttersL", -25f, 68f, 45f, 14f),
        new Zone("STARBOARD RIBS", "spine2", "Zone_ShuttersR", 25f, 68f, 45f, 14f),
        new Zone("PORT ELBOW", "foreL", "Zone_ElbowL", -36.3f, 42.8f, 44.7f, 12f),
        new Zone("STARBOARD ELBOW", "foreR", "Zone_ElbowR", 36.3f, 42.8f, 44.7f, 12f),
        new Zone("PORT KNEE", "shinL", "Zone_KneeL", -25f, 31.6f, 17.5f, 12f),
        new Zone("STARBOARD KNEE", "shinR", "Zone_KneeR", 25f, 31.6f, 17.5f, 12f),
        new Zone("TAIL ROOT", "tail1", "Zone_TailRoot", 0f, 57f, -20f, 13f),
        new Zone("CORE", "spine2", "Core", 0f, 68f, 45f, 14f),
    };

    public static readonly Hull[] Hulls =
    {
        new Hull("root", "spine1", 15f, KaijuZone.Core), new Hull("spine1", "spine3", 23f, KaijuZone.Core),
        new Hull("spine3", "neck2", 15f, KaijuZone.Core), new Hull("neck2", "head", 9f, KaijuZone.Throat), new Hull("head", "mouth", 10f),
        new Hull("tail1", "tail4", 9f, KaijuZone.TailRoot), new Hull("tail4", "tail9", 5f),
        new Hull("armL", "foreL", 9f, KaijuZone.ElbowL), new Hull("foreL", "handL", 8f, KaijuZone.ElbowL), new Hull("handL", "finger2L", 7f),
        new Hull("armR", "foreR", 9f, KaijuZone.ElbowR), new Hull("foreR", "handR", 8f, KaijuZone.ElbowR), new Hull("handR", "finger2R", 7f),
        new Hull("thighL", "shinL", 9f, KaijuZone.KneeL), new Hull("shinL", "footL", 7f, KaijuZone.KneeL), new Hull("footL", "toe2L", 6f),
        new Hull("thighR", "shinR", 9f, KaijuZone.KneeR), new Hull("shinR", "footR", 7f, KaijuZone.KneeR), new Hull("footR", "toe2R", 6f),
    };

    // In the order of KaijuGait: fore left, fore right, hind left, hind right.
    public static readonly Leg[] Legs =
    {
        new Leg("armL", "foreL", "handL", -31f, 72f), new Leg("armR", "foreR", "handR", 31f, 72f),
        new Leg("thighL", "shinL", "footL", -19f, -1f), new Leg("thighR", "shinR", "footR", 19f, -1f),
    };

    internal struct Turn
    {
        public Vector3 Loc;
        public Quaternion Rot;
    }

    /// <summary>One line "pose name", then a line a bone: name, offset x y z, rotation x y z w, scale.</summary>
    public static Dictionary<string, Turn[]> ReadPoses(string text, Dictionary<string, int> bones)
    {
        var poses = new Dictionary<string, Turn[]>(StringComparer.Ordinal);
        Turn[] pose = null;
        foreach (string line in text.Split('\n'))
        {
            string[] w = line.Trim().Split(' ');
            if (w.Length == 2)
            {
                poses[w[1]] = pose = new Turn[bones.Count];
                for (int i = 0; i < pose.Length; i++) pose[i].Rot = Quaternion.identity;
            }
            else if (w.Length == 9 && pose != null && bones.TryGetValue(w[0], out int at))
                pose[at] = new Turn { Loc = new Vector3(F(w[1]), F(w[2]), F(w[3])), Rot = new Quaternion(F(w[4]), F(w[5]), F(w[6]), F(w[7])) };
        }
        return poses;
    }

    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
}
