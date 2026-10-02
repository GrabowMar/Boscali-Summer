using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using UnityEngine;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMapProjection
    {
        public static bool Relief => ModuleServices.TryGet(out IMapProjection p) && p.IsActive;

        public static int Revision => ModuleServices.TryGet(out IMapProjection p) && p.IsActive ? p.Revision : 0;

        public static Vector3 At(DynamicMap map, Transform layer, float x, float z)
        {
            float f = map.mapDisplayFactor;
            if (map.mapImage == null || !ModuleServices.TryGet(out IMapProjection p) || !p.IsActive
                || !p.TryProject(x, z, out float px, out float py)) return new Vector3(x * f, z * f, 0f);
            var image = (RectTransform)map.mapImage.transform;
            Vector3 local = layer.InverseTransformPoint(image.TransformPoint(new Vector3(px, py, 0f)));
            return new Vector3(local.x, local.y, 0f);
        }
    }
}
