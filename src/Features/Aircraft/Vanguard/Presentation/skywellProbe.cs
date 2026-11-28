using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed partial class SkywellVisuals
    {
        private static readonly bool SimRun = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));

        internal static float ServeGapMax, ServeGapMin = 999f;
        internal static int ServeGapSamples;

        internal static float ProbeReachMax, ProbeBoomMax, ProbeSpreadMax, ProbeTiltMin = 90f, ProbeFanTurns, ProbeTetherMax;

        internal static int ProbeJoints;

        internal static float ProbeMinSeparation = 999f;
        internal static string TenderProbe = "none";

        private static float nextSeparation;

        internal static bool TenderWorld(uint tanker, out Vector3 pos)
        {
            pos = default;
            if (Instance == null || !Instance.rigs.TryGetValue(tanker, out Rig rig) || !rig.Tender.Ok) return false;
            pos = rig.Tender.T.position;
            return true;
        }

        private static void Measure(Rig rig, SkywellView v, Aircraft px, bool poseOn, bool working, Vector3 pos)
        {
            ProbeReachMax = Mathf.Max(ProbeReachMax, rig.Reach);
            ProbeBoomMax = Mathf.Max(ProbeBoomMax, rig.Swing);
            Transform tt = rig.Tanker.transform;
            TenderProbe = $"{v.State} pose={(rig.PoseStage == StageFuel ? "fuel" : rig.PoseStage == StageStation ? "ammo" + rig.PoseStation : rig.PoseStage == StageBelly ? "belly" : "tow")} " +
                          $"job={v.Job}/{v.JobIndex}of{v.JobCount} tender={tt.InverseTransformPoint(pos).ToString("F1")} gap={rig.Gap:F1} arm={rig.ArmClock:F1}s " +
                          $"boom={rig.Swing:F2} reach={rig.Reach:F2} unfold={rig.Unfold:F2} rounds={v.Rounds} tilt={rig.Tilt:F0}";
            if (v.State != TenderState.Service || !poseOn || px == null) return;
            Bounds b = SkywellBoard.LocalBounds(px);
            float gap = SkywellTender.BoxDistance(px.transform.InverseTransformPoint(pos), b.center, b.extents);
            ServeGapMax = Mathf.Max(ServeGapMax, gap);
            ServeGapMin = Mathf.Min(ServeGapMin, gap);
            ServeGapSamples++;
        }

        private static void SampleSeparation()
        {
            if (Time.unscaledTime < nextSeparation) return;
            nextSeparation = Time.unscaledTime + 0.25f;
            IReadOnlyList<Aircraft> all = UnitRegistry.allAircraft;
            for (int i = 0; i < all.Count; i++)
            {
                Aircraft a = all[i];
                if (a == null || a.disabled) continue;
                for (int j = i + 1; j < all.Count; j++)
                {
                    Aircraft c = all[j];
                    if (c == null || c.disabled || c.NetworkHQ != a.NetworkHQ) continue;
                    ProbeMinSeparation = Mathf.Min(ProbeMinSeparation, Vector3.Distance(a.transform.position, c.transform.position));
                }
            }
        }
    }
}
