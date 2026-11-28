using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class HamilcarHud
    {
        private const string Owner = "vanguard.hamilcar";
        private const string Channel = "vg.hamilcar";

        public static void Held(string gliderKey, float metres, HamilcarPhase phase, float progress = 0f)
        {
            if (Board(out IHudBoard board))
                VanguardHudFeeds.Acquire(board, Owner, Channel, gliderKey)?.Set(HudTone.Info, HamilcarProfile.HudText(metres), HamilcarProfile.HudDetail(phase), progress);
        }

        public static void Notice(HudTone tone, string text, string detail)
        {
            if (Board(out IHudBoard board)) board.Notice(Channel, tone, text, detail);
        }

        private static bool Board(out IHudBoard board)
        {
            if (!ModuleServices.TryGet(out board)) return false;
            VanguardHudFeeds.DeclareChannel(Channel, "HAMILCAR");
            return true;
        }
    }
}
