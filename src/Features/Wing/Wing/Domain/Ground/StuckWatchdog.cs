using BoscaliSummer.Core.Math;
namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum WatchdogAction : byte { None, Reroute, Relocate }

    internal sealed class StuckWatchdog
    {
        public static float RerouteSeconds = 20f, RelocateSeconds = 30f, ProgressMetres = 1f;

        private Vec3 anchor;
        private bool primed, rerouted, relocated;
        private float stuck;

        public WatchdogAction Update(Vec3 pos, bool waiting, float dt)
        {
            if (!primed || waiting || (pos - anchor).Length > ProgressMetres)
            {
                primed = true;
                anchor = pos;
                stuck = 0f;
                rerouted = false;
                return WatchdogAction.None;
            }
            stuck += dt;
            if (!relocated && stuck >= RelocateSeconds)
            {
                relocated = true;
                return WatchdogAction.Relocate;
            }
            if (!rerouted && stuck >= RerouteSeconds)
            {
                rerouted = true;
                return WatchdogAction.Reroute;
            }
            return WatchdogAction.None;
        }

        public void Rearm(Vec3 pos)
        {
            rerouted = relocated = false;
            Restart(pos);
        }

        public void Restart(Vec3 pos)
        {
            anchor = pos;
            stuck = 0f;
        }
    }
}
