using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal struct MissileTrack
    {
        public int Id;
        public string Name;
        public float OwnM;
        public float TargetM;
        public bool HasTarget;
        public string TargetName;
        public float AgeS;
    }

    internal static class MissileTracks
    {
        public const int MaxShown = 3;

        public const float BlindCautionAgeS = 5f;

        private static readonly char[] Scratch = new char[64];

        public static HudTone ToneFor(in MissileTrack t) =>
            !t.HasTarget && t.AgeS > BlindCautionAgeS ? HudTone.Caution : HudTone.Info;

        public static string LineText(in MissileTrack t, AvUnits units)
        {
            char[] buf = Scratch;
            int len = AvNumFormat.Append(buf, 0, "MSL ");
            len = AvUnitTable.DistanceReading(buf, len, t.OwnM, units);
            if (t.HasTarget)
            {
                len = AvNumFormat.Append(buf, len, " · TGT ");
                len = AvUnitTable.DistanceReading(buf, len, t.TargetM, units);
            }
            else
            {
                len = AvNumFormat.Append(buf, len, " · NO TGT");
            }
            return new string(buf, 0, len);
        }

        public static string DetailText(in MissileTrack t)
        {
            string name = Clip(t.Name, 14);
            if (!t.HasTarget || string.IsNullOrEmpty(t.TargetName)) return name + " · BLIND";
            return name + " → " + Clip(t.TargetName, 14);
        }

        public static float BarFor(in MissileTrack t)
        {
            if (!t.HasTarget || float.IsNaN(t.OwnM) || float.IsNaN(t.TargetM)) return 0f;
            float total = t.OwnM + t.TargetM;
            if (total < 1f) return 0f;
            return Math.Max(0f, Math.Min(1f, t.OwnM / total));
        }

        public static string Status(int count, float closestOwnM, AvUnits units)
        {
            if (count <= 0) return string.Empty;
            char[] buf = Scratch;
            int len = AvNumFormat.Write(buf, 0, count, 0);
            len = AvNumFormat.Append(buf, len, count == 1 ? " MSL · " : " MSL · CLOSEST ");
            len = AvUnitTable.DistanceReading(buf, len, closestOwnM, units);
            return new string(buf, 0, len);
        }

        private static string Clip(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return "--";
            string upper = value.Trim().ToUpperInvariant();
            return upper.Length <= max ? upper : upper.Substring(0, max - 1) + "…";
        }
    }
}
