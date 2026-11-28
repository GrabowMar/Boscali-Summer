using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal struct CargoLoad
    {
        public CargoKind Kind;

        public string Name;

        public int Station;
        public int Ammo, Max;
        public bool Selected;
    }

    internal enum CargoLight : byte { Red, Amber, Green }

    internal enum CargoCheck : byte { NotApplicable, Fail, Pass }

    internal struct CargoScope
    {
        public CargoKind Kind;
        public string Name;
        public int Station, Ammo, Max, Troops, Cargo, Gliders;
        public bool Selected, Safe, Reloading, ZoneAvailable, UsesLandingZone, HasZone, HasReach;

        public float DistanceM, ReachM;

        public float BearingDeg, HeightM, GroundMps, ClosingMps;

        public CargoLoad[] Loads;
        public int LoadCount;
    }

    internal static class CargoManifestRules
    {
        public const int MaxLoads = 4;

        public const int TeamSize = 4;

        public static bool Present(in CargoScope d) => d.Kind != CargoKind.None && d.Troops + d.Cargo + d.Gliders > 0;
        public static bool InRange(in CargoScope d) => d.HasZone && d.HasReach && d.DistanceM >= 0f && d.ReachM >= 0f && d.DistanceM <= d.ReachM;

        public static string Status(in CargoScope d)
        {
            if (d.Reloading) return "RELOADING";
            if (d.Ammo <= 0) return "LOAD EXPENDED";
            if (!d.Selected) return "SELECT LOAD";
            if (d.Safe) return "SAFETY ON";
            if (!d.UsesLandingZone) return "NATIVE RELEASE";
            if (!d.ZoneAvailable && !d.HasZone) return "NATIVE TARGET";
            if (!d.HasZone) return "SET DROP ZONE";
            if (!d.HasReach) return "ZONE ASSIGNED";
            return InRange(d) ? "IN DROP RANGE" : "OUT OF REACH";
        }

        public static CargoLight Light(in CargoScope d)
        {
            if (d.Reloading || d.Ammo <= 0 || !d.Selected || d.Safe) return CargoLight.Red;
            if (!d.UsesLandingZone || !d.ZoneAvailable && !d.HasZone) return CargoLight.Green;
            if (!d.HasZone) return CargoLight.Amber;
            if (!d.HasReach) return CargoLight.Green;
            return InRange(d) ? CargoLight.Green : CargoLight.Red;
        }

        public static string Hint(in CargoScope d)
        {
            if (d.Reloading) return "WAIT FOR THE RELOAD";
            if (d.Ammo <= 0) return "THIS STATION IS EMPTY";
            if (!d.Selected) return "SELECT IT IN WEAPONS";
            if (d.Safe) return "TURN THE SAFETY OFF";
            if (!d.UsesLandingZone) return "FIRE THE STATION TO DROP";
            if (!d.ZoneAvailable && !d.HasZone) return "IT AIMS AT ITS TARGET";
            if (!d.HasZone) return "DROPS FOLLOW THE TARGET";
            if (!d.HasReach) return "IT FLIES TO THE ZONE";
            return InRange(d) ? "IN THE WINDOW - DROP" : "FLY TOWARD THE DZ";
        }

        public static string LightWord(CargoLight light) => light == CargoLight.Green ? "GREEN LIGHT" : light == CargoLight.Amber ? "AMBER LIGHT" : "RED LIGHT";

        public static CargoCheck LoadCheck(in CargoScope d) => d.Selected && d.Ammo > 0 && !d.Reloading ? CargoCheck.Pass : CargoCheck.Fail;
        public static CargoCheck SafetyCheck(in CargoScope d) => d.Safe ? CargoCheck.Fail : CargoCheck.Pass;

        public static CargoCheck ZoneCheck(in CargoScope d) => !d.UsesLandingZone || !d.ZoneAvailable && !d.HasZone ? CargoCheck.NotApplicable : d.HasZone ? CargoCheck.Pass : CargoCheck.Fail;

        public static CargoCheck ReachCheck(in CargoScope d) => !d.HasZone || !d.HasReach ? CargoCheck.NotApplicable : InRange(d) ? CargoCheck.Pass : CargoCheck.Fail;

        public static float WindowSeconds(in CargoScope d)
        {
            if (!d.HasZone || !d.HasReach || float.IsNaN(d.DistanceM) || float.IsNaN(d.ReachM)) return float.NaN;
            if (d.DistanceM <= d.ReachM) return 0f;
            return d.ClosingMps > 1f ? (d.DistanceM - d.ReachM) / d.ClosingMps : float.PositiveInfinity;
        }

        private static readonly float[] PlotSteps = { 500f, 1000f, 2000f, 3000f, 5000f, 7500f, 10000f, 15000f, 20000f, 30000f, 50000f, 75000f, 100000f };

        public static float PlotRangeM(float distanceM, float reachM)
        {
            float d = float.IsNaN(distanceM) || distanceM < 0f ? 0f : distanceM, r = float.IsNaN(reachM) || reachM < 0f ? 0f : reachM;
            float need = r > 0f ? Math.Max(r * 1.3f, Math.Min(d * 1.1f, r * 4f)) : d * 1.1f;
            foreach (float step in PlotSteps) if (step >= need) return step;
            return PlotSteps[PlotSteps.Length - 1];
        }

        public static string KindWord(CargoKind kind) => kind == CargoKind.Paratroopers ? "HALO" : kind == CargoKind.Troops ? "TROOPS" : kind == CargoKind.Glider ? "GLIDER" : "CARGO";
    }
}
