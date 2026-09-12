using System;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Trenches.Domain;

namespace BoscaliSummer.Features.Trenches.Runtime
{
    internal sealed class TrenchLine
    {
        public const int MaximumCurvePoints = TrenchTraceMath.MaximumStations;

        public int Id { get; }
        public string Name { get; set; }
        public FactionHQ OwnerHq { get; set; }

        public int OwnerHash { get; set; }
        public TrenchStage Stage { get; set; }
        public float Pressure { get; }
        public Vector3 Center { get; private set; }
        public float Radius { get; private set; }
        public float NextGrowthAt { get; set; }
        public bool Suppressed { get; set; }
        public bool Overrun { get; set; }
        public float RetireAt { get; set; }
        public int DefenderCount { get; set; }

        public float DugAt { get; set; }

        public float HostileSince { get; set; } = -1f;

        public float OwnedSince { get; set; } = -1f;

        public int BeltRefusals { get; set; }

        public Vector3[] Base { get; }

        public Vector3[] Inward { get; }

        public float[] Offset { get; }

        public float StationSpacing { get; }

        public Vector3[] Curve { get; set; }

        public Vector3[] Threat { get; set; }

        public Vector3[] Anchors { get; set; }

        public Vector3[] Nodes { get; private set; }

        public Vector3[] Support { get; set; }
        public Vector3[] SupportAnchors { get; set; }
        public Vector3[] Redoubt { get; set; }
        public Vector3[][] Links { get; set; }
        public Vector3[][] Spurs { get; set; }

        public Func<Vector3, bool> Validator { get; set; }

        public TrenchLine(int id, string name, FactionHQ owner, float pressure, float stationSpacing,
            Vector3[] baseCurve, Vector3[] inward, float[] offset, Vector3[] curve, Vector3[] threat)
        {
            Id = id;
            Name = name;
            OwnerHq = owner;
            Pressure = pressure;
            StationSpacing = stationSpacing;
            Base = baseCurve;
            Inward = inward;
            Offset = offset;
            Curve = curve;
            Threat = threat;
            Stage = TrenchStage.Scrape;
            Validate();
        }

        public void Validate()
        {
            Nodes = null;
            if (Curve == null || Curve.Length == 0) return;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < Curve.Length; i++) sum += Curve[i];
            Center = sum / Curve.Length;

            float maxSq = 0f;
            for (int i = 0; i < Curve.Length; i++)
            {
                float dSq = (Curve[i] - Center).sqrMagnitude;
                if (dSq > maxSq) maxSq = dSq;
            }
            Radius = Mathf.Sqrt(maxSq) + 20f;

            Nodes = TrenchPlanner.SampleAnchors(Curve, TrenchTraceMath.NodeSpacingFor(CurveLengthXz(Curve)));
        }

        private static float CurveLengthXz(Vector3[] curve)
        {
            float total = 0f;
            for (int i = 1; i < curve.Length; i++)
            {
                total += Scalar.Distance2D(curve[i].x, curve[i].z, curve[i - 1].x, curve[i - 1].z);
            }
            return total;
        }

        public bool Contains(Vector3 position)
            => Validator == null || Validator(position);

        public static TrenchLine FromNetwork(int id, int ownerHash, TrenchStage stage,
            Vector3[] curve, Vector3[] threat, Vector3[] support, Vector3[] redoubt,
            Vector3[][] links, Vector3[][] spurs)
        {
            var line = new TrenchLine(id, "Trench_" + id, null, 0f, 10f,
                Array.Empty<Vector3>(), Array.Empty<Vector3>(), Array.Empty<float>(), curve, threat);
            line.OwnerHash = ownerHash;
            line.Stage = stage;
            line.Support = support;
            line.Redoubt = redoubt;
            line.Links = links;
            line.Spurs = spurs;
            line.Anchors = TrenchPlanner.SampleAnchors(curve, TrenchPlanner.AnchorSpacing);
            line.SupportAnchors = TrenchPlanner.SampleAnchors(support, TrenchPlanner.AnchorSpacing);
            line.Validate();
            return line;
        }

        public Vector3 ThreatAt(Vector3 position)
        {
            if (Threat == null || Threat.Length == 0) return Vector3.forward;
            if (Curve == null || Curve.Length == 0) return Threat[0];
            int best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < Curve.Length; i++)
            {
                float dx = Curve[i].x - position.x, dz = Curve[i].z - position.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return Threat[best];
        }
    }
}
