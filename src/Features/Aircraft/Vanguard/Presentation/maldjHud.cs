using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class MaldjHud : MonoBehaviour, ISceneService
    {
        internal const string Channel = "vg.maldj";
        private const float Refresh = 0.15f;
        private IHudLine line;
        private float next;

        public void ResetForScene()
        {
            MaldjEmitter.ResetScene();
            next = 0f;
            Release();
        }

        private void OnDestroy() => Release();

        private void Update()
        {
            if (Time.time < next) return;
            next = Time.time + Refresh;
            if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.disabled ||
                !ModuleServices.TryGet(out IHudBoard board))
            {
                Release();
                return;
            }
            MaldjEmitter emitter = MaldjEmitter.FindOwned(local);
            if (emitter == null)
            {
                Release();
                return;
            }
            VanguardHudFeeds.DeclareChannel(Channel, "SHADOW");
            line ??= VanguardHudFeeds.Acquire(board, "vanguard.maldj", Channel, "missile");
            Unit target = emitter.LockedTarget();
            float range = target != null ? emitter.RangeTo(target) : MaldjShadow.JamRange;
            string detail = target != null ? target.unitName + " " + (range / 1000f).ToString("F1") + " KM" : null;
            line?.Set(emitter.Jamming || target == null ? HudTone.Caution : HudTone.Info, target == null ? "NO TARGET" :
                emitter.Jamming ? "TARGET JAMMED" : "INBOUND", detail, 1f - Mathf.Clamp01(range / MaldjShadow.JamRange));
        }

        private void Release()
        {
            line?.Release();
            line = null;
        }
    }
}
