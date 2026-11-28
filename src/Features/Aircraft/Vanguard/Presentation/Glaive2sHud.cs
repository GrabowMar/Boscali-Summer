using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class Glaive2sHud
    {
        private const string Owner = "vanguard.glaive2s";
        private const string Channel = "vg.glaive2s";
        private static readonly string[] Ammo = new string[GlaiveProfile.Rounds + 1];

        public static void Show(string droneKey,GlaivePhase phase,int roundsLeft,float slide)
        {
            roundsLeft=System.Math.Max(0,System.Math.Min(roundsLeft,GlaiveProfile.Rounds));
            if (!ModuleServices.TryGet(out IHudBoard board)) return;
            VanguardHudFeeds.DeclareChannel(Channel,"SPECTRE");
            HudTone tone=phase == GlaivePhase.Depart ? (roundsLeft <= 0 ? HudTone.Warning : HudTone.Caution)
                : phase == GlaivePhase.Orbit && slide >= GlaiveProfile.HandOffShown ? HudTone.Caution : HudTone.Info;
            VanguardHudFeeds.Acquire(board, Owner,Channel,droneKey)?.Set(tone,GlaiveProfile.HudText(phase,roundsLeft,slide),
                Ammo[roundsLeft] ??= "30MM " + roundsLeft,roundsLeft/(float)GlaiveProfile.Rounds);
        }
    }
}
