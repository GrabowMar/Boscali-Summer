using UnityEngine;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal struct BoardLook
    {
        public float Stores, Shell, Page, Wing;

        public float Log, Cue, Comms;

        public float All;

        public static BoardLook Rest => new BoardLook { Stores = 1f, Shell = 1f, Page = 1f, Wing = 1f, Log = 1f, Cue = 1f, Comms = 1f, All = 1f };
    }

    internal sealed partial class StatusPanel
    {
        private CanvasGroup routeGroup, cornerGroup, storesGroup, shellGroup, scopeGroup, statusGroup, airframeGroup;

        private static CanvasGroup Quiet(GameObject go)
        {
            CanvasGroup group = go.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
            return group;
        }

        public void ApplyLook(in BoardLook look)
        {
            Set(rootGroup, look.All);
            Set(storesGroup, look.Stores);
            Set(shellGroup, look.Shell);
            if (shellVector != null && shellVector.canvasRenderer.GetAlpha() != look.Shell) shellVector.canvasRenderer.SetAlpha(look.Shell);
            Set(scopeGroup, look.Page);
            Set(statusGroup, look.Page);
            Set(airframeGroup, look.Page);
            for (int i = 1; i < pageSurfaces.Length; i++) if (pageSurfaces[i] != null) Set(pageSurfaces[i].Group, look.Wing);
            Set(logGroup, look.Log * look.All);
            Set(cueGroup, look.Cue * look.All);
            Set(routeGroup, look.Cue * look.All);
            Set(cornerGroup, look.Comms * look.All);
        }

        private static void Set(CanvasGroup group, float alpha)
        {
            if (group != null && group.alpha != alpha) group.alpha = alpha;
        }
    }
}
