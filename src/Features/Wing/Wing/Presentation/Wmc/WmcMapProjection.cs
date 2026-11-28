using System;
using System.Reflection;
using UnityEngine;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMapProjection
    {
        private const string ReliefType = "BoscaliSummer.Modules."
            + "Command.Presentation.MapUi.MfdTerrainRelief";

        private delegate bool ProjectFn(float worldX, float worldZ, Rect rect, out Vector2 point);

        private static bool looked;
        private static Func<bool> isDrawing;
        private static Func<int> revision;
        private static ProjectFn project;

        public static bool Relief
        {
            get
            {
                if (!looked) Look();
                if (isDrawing == null) return false;
                try
                {
                    return isDrawing();
                }
                catch (Exception)
                {
                    isDrawing = null;
                    return false;
                }
            }
        }

        public static int Revision => Relief && revision != null ? revision() : 0;

        public static Vector3 At(DynamicMap map, Transform layer, float x, float z)
        {
            float f = map.mapDisplayFactor;
            if (!Relief || project == null || map.mapImage == null) return new Vector3(x * f, z * f, 0f);
            var image = (RectTransform)map.mapImage.transform;
            if (!project(x, z, image.rect, out Vector2 p)) return new Vector3(x * f, z * f, 0f);
            Vector3 local = layer.InverseTransformPoint(image.TransformPoint(new Vector3(p.x, p.y, 0f)));
            return new Vector3(local.x, local.y, 0f);
        }

        private static void Look()
        {
            looked = true;
            try
            {
                Type t = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.GetName().Name != "BoscaliSummer") continue;
                    t = a.GetType(ReliefType, false);
                    break;
                }
                if (t == null) return;
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo drawing = t.GetProperty("IsDrawing", any)?.GetGetMethod(true);
                MethodInfo rev = t.GetProperty("ViewRevision", any)?.GetGetMethod(true);
                MethodInfo proj = t.GetMethod("TryProject", any, null,
                    new[] { typeof(float), typeof(float), typeof(Rect), typeof(Vector2).MakeByRefType() }, null);
                if (drawing == null || proj == null)
                {
                    WingLog.Logger.LogWarning("[WMC] Boscali Summer's map relief has no projection WMC knows; its routes stay on the flat map");
                    return;
                }
                isDrawing = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), drawing);
                project = (ProjectFn)Delegate.CreateDelegate(typeof(ProjectFn), proj);
                if (rev != null) revision = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), rev);
                WingLog.Verbose("[WMC] routes follow Boscali Summer's 3D map relief");
            }
            catch (Exception e)
            {
                isDrawing = null;
                project = null;
                WingLog.Logger.LogWarning("[WMC] could not read Boscali Summer's map relief (" + e.Message + "); routes stay on the flat map");
            }
        }
    }
}
