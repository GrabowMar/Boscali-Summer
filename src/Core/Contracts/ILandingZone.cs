using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ILandingZone
    {
        bool HasLocal { get; }

        bool TryGetLocal(out GlobalPosition point);

        void SetLocal(GlobalPosition point);

        void ClearLocal();

        float ReachM(bool halo, float heightAboveZone);
    }

    internal static class LandingZones
    {
        private static readonly Dictionary<Unit, GlobalPosition> ByLauncher = new Dictionary<Unit, GlobalPosition>();
        private static readonly List<Unit> Stale = new List<Unit>();

        public static bool TryGet(Unit launcher, out GlobalPosition point)
        {
            point = default;
            if (launcher == null || !ByLauncher.TryGetValue(launcher, out point)) return false;
            if (!launcher.disabled) return true;
            ByLauncher.Remove(launcher);
            return false;
        }

        public static void Order(Unit launcher, GlobalPosition? point)
        {
            if (launcher == null) return;
            Stale.Clear();
            foreach (KeyValuePair<Unit, GlobalPosition> pair in ByLauncher)
                if (pair.Key == null || pair.Key.disabled) Stale.Add(pair.Key);
            for (int i = 0; i < Stale.Count; i++) ByLauncher.Remove(Stale[i]);
            if (point.HasValue) ByLauncher[launcher] = point.Value;
            else ByLauncher.Remove(launcher);
        }

        public static void Clear() => ByLauncher.Clear();
    }
}
