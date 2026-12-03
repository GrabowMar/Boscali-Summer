using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class KestrelHud
    {
        private const string Owner = "vanguard.kestrel";
        private const string Channel = "vg.kestrel";

        public static void Show(string droneKey, KestrelPhase phase, float stationLeft, string detail)
        {
            if (!ModuleServices.TryGet(out IHudBoard board)) return;
            VanguardHudFeeds.DeclareChannel(Channel, "KESTREL");
            VanguardHudFeeds.Acquire(board, Owner, Channel, droneKey)?.Set(phase == KestrelPhase.Depart ? HudTone.Caution : HudTone.Info,
                KestrelProfile.HudText(phase, stationLeft), phase == KestrelPhase.Transit ? "TO RECON ORBIT"
                    : phase == KestrelPhase.Depart ? "LASER OFF" : detail, stationLeft / KestrelProfile.StationSeconds);
        }
    }
}
