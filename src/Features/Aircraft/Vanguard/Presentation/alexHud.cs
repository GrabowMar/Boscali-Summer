using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class AlexHud : MonoBehaviour, ISceneService
    {
        private const string Owner = "vanguard.alex";
        private const string Channel = "vg.alex";
        private const float Refresh = 0.2f;

        private IHudBoard board;
        private IHudLine line, adrift;
        private float next;
        private uint lastHost, lastDecoy;

        public void ResetForScene()
        {
            Drop();
            lastHost = lastDecoy = 0;
        }

        private void OnDestroy() => Drop();

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + Refresh;
            if (board == null && !ModuleServices.TryGet(out board)) return;
            VanguardHudFeeds.DeclareChannel(Channel, "KITE");
            if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled)
            {
                Drop();
                return;
            }
            uint host = me.persistentID.Id;
            if (host != lastHost)
            {
                lastHost = host;
                lastDecoy = 0;
            }
            bool towing = AlexBoard.TowedBy(host, out AlexView on);
            bool loose = AlexBoard.FreeOf(host, out AlexView free);
            if (lastDecoy != 0 && (!towing || on.Decoy != lastDecoy))
            {
                Ended(lastDecoy);
                lastDecoy = 0;
            }
            if (towing && on.Decoy != lastDecoy)
            {
                lastDecoy = on.Decoy;
                board.Notice(Channel, HudTone.Info, "KITE AWAY");
            }
            if (towing) ShowTowed(on, me);
            else Release(ref line);
            if (loose) ShowAdrift(free);
            else Release(ref adrift);
        }

        private void Ended(uint decoy)
        {
            if (AlexBoard.Views.TryGetValue(decoy, out AlexView cut) && cut.State == KiteState.Free)
                board.Notice(Channel, cut.Reason == KiteCut.Snap || cut.Reason == KiteCut.Low ? HudTone.Warning : HudTone.Info,
                    AlexKite.CutText(cut.Reason, cut.Dragged));
            else board.Notice(Channel, HudTone.Caution, "KITE LOST");
        }

        private void ShowTowed(AlexView view, Aircraft me)
        {
            line ??= VanguardHudFeeds.Acquire(board, Owner, Channel, "status");

            bool podSelected = AlexFire.IsPod(me.weaponManager != null ? me.weaponManager.currentWeaponStation : null);
            int severity = AlexKite.Severity(view.Pips, view.Captured);
            line?.Set(severity == 2 ? HudTone.Warning : severity == 1 ? HudTone.Caution : HudTone.Info,
                AlexKite.StatusText(view.Pips), AlexKite.LineDetail(view.Line, view.Captured, podSelected),
                view.Line / TowedTrail.NearLine);
        }

        private void ShowAdrift(AlexView view)
        {
            adrift ??= VanguardHudFeeds.Acquire(board, Owner, Channel, "adrift");
            float left = Mathf.Max(0f, view.FreeLeft - (Time.unscaledTime - view.Stamp));
            adrift?.Set(HudTone.Info, "KITE ADRIFT", "SELF-DESTRUCT " + Mathf.CeilToInt(left) + " s", left / AlexKite.FreeSeconds);
        }

        private static void Release(ref IHudLine held)
        {
            held?.Release();
            held = null;
        }

        private void Drop()
        {
            Release(ref line);
            Release(ref adrift);
        }
    }
}
