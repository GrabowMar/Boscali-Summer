using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class Glaive2sHud
    {
        private const string Owner = "vanguard.glaive2s";
        private const string Channel = "vg.glaive2s";
        private static readonly string[] Ammo = new string[GlaiveProfile.Rounds + 1];
        private static readonly string[,] Survey = new string[GlaiveProfile.SurveyCap + 1, GlaiveProfile.Rounds + 1];

        public static void Show(string droneKey, GlaivePhase phase, int roundsLeft, float slide, int spotted, bool lasing)
        {
            roundsLeft=System.Math.Max(0,System.Math.Min(roundsLeft,GlaiveProfile.Rounds));
            spotted = System.Math.Max(0, System.Math.Min(spotted, GlaiveProfile.SurveyCap));
            if (!ModuleServices.TryGet(out IHudBoard board)) return;
            VanguardHudFeeds.DeclareChannel(Channel,"SPECTRE");
            HudTone tone=phase == GlaivePhase.Depart ? (roundsLeft <= 0 ? HudTone.Warning : HudTone.Caution)
                : phase == GlaivePhase.Orbit && slide >= GlaiveProfile.HandOffShown ? HudTone.Caution : HudTone.Info;
            string text = phase == GlaivePhase.Orbit && slide < GlaiveProfile.HandOffShown
                ? (lasing ? "SPECTRE LASING" : "SPECTRE SURVEY") : GlaiveProfile.HudText(phase, roundsLeft, slide);
            string status = Ammo[roundsLeft] ??= "30MM " + roundsLeft;
            if (phase == GlaivePhase.Orbit)
                status = Survey[spotted, roundsLeft] ??= "SPOT " + spotted + "  " + status;
            VanguardHudFeeds.Acquire(board, Owner, Channel, droneKey)?.Set(tone, text, status, roundsLeft / (float)GlaiveProfile.Rounds);
        }
    }
}
