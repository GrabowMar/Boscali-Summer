using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Core.Ui
{
    internal abstract class HudLineWidget : MonoBehaviour, ISceneService
    {
        private IHudBoard board;
        private IHudLine line;
        private float nextRefresh;

        protected abstract string Owner { get; }

        protected abstract string ChannelKey { get; }

        protected virtual float RefreshSeconds => 0.25f;

        public void ResetForScene()
        {
            Release();
            nextRefresh = 0f;
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + RefreshSeconds;

            if (!ModuleServices.TryGet(out board)) return;
            if (!WantsLine())
            {
                Release();
                return;
            }

            line = board.Acquire(Owner, ChannelKey, "widget");
            if (line == null) return;
            Write(line);
        }

        protected virtual bool WantsLine() => true;

        protected abstract void Write(IHudLine line);

        private void Release()
        {
            if (line == null) return;
            line.Release();
            line = null;
        }
    }
}
