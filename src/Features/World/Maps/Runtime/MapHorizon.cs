using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapHorizon
    {
        private static readonly int Far = Shader.PropertyToID("_HorizonFar");

        internal static void Attach(Transform root)
        {
            Transform horizon = root != null ? root.Find("Horizon") : null;
            if (horizon == null) return;
            horizon.gameObject.layer = 0;
            foreach (Collider solid in horizon.GetComponentsInChildren<Collider>(true)) solid.enabled = false;
            foreach (Renderer drawn in horizon.GetComponentsInChildren<Renderer>(true))
            {
                drawn.shadowCastingMode = ShadowCastingMode.Off;
                drawn.receiveShadows = false;
                drawn.lightProbeUsage = LightProbeUsage.Off;
            }
            Camera main = Camera.main;
            float far = main != null ? main.farClipPlane : 0f;
            Shader.SetGlobalFloat(Far, far);
            MapCatalog.Log?.LogInfo("[Maps] horizon attached: far plane " + far.ToString("F0") + " m");
        }
    }
}
