using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Ground;
namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal struct EjectFacts
    {
        public bool Host;
        public bool Released, PlayerFlown;

        public bool Lost;
        public bool PilotDead;

        public bool Ejected;

        public bool Supervised;
        public GroundPhase Phase;

        public bool Landing;

        public bool SettledDown;
        public float RadarAlt, Speed;
    }

    internal static class EjectRules
    {
        public static float LandedHeight = 5f, LandedSpeed = 2.5f;

        public static float HoverSpeed = 2f;

        public static bool Guarded(bool disabled, bool released, bool supervised, bool landing) =>
            !disabled && !released && (supervised || landing);

        public static string Refusal(in EjectFacts f)
        {
            if (!f.Host) return "host only";
            if (f.Released || f.PlayerFlown) return "not flying for the wing";
            if (f.Lost) return "aircraft already lost";
            if (f.PilotDead) return "pilot dead";
            if (f.Ejected) return "already ejected";
            if (f.Supervised)
                return f.Phase == GroundPhase.ClimbOut || f.Phase == GroundPhase.LiftOff ? "still climbing out" : "on the ground, send it home";
            if (f.Landing) return "landing";
            if (f.SettledDown || (f.RadarAlt < LandedHeight && f.Speed < LandedSpeed)) return "on the ground";
            if (f.Speed < HoverSpeed) return "hovering, land it or send it home";
            return null;
        }
    }
}
