using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    [DefaultExecutionOrder(100)]
    internal sealed class MapUiManager : MonoBehaviour, ISceneService
    {
        private float nextRefresh;
        private int screenCount = -1;
        private Vector2 canvasSize;
        private bool mapWasMaximized;
        private void LateUpdate()
        {
            MapCursor.Tick();
            if (!DynamicMap.mapMaximized)
            {
                if (mapWasMaximized)
                {
                    MfdMapInteractions.Restore();
                    MfdTerrainRelief.Restore();
                    MapUiAccess.RestoreNativeFeed();
                    mapWasMaximized = false;
                }
                MfdTerrainRelief.Prewarm();
                return;
            }
            mapWasMaximized = true;
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.1f;
                var map = SceneSingleton<DynamicMap>.i;
                var canvas = map == null ? null : map.maximizedMapCanvas;
                var mfd = MfdPanelInstaller.ResolveMfd(canvas);
                if (mfd != null && canvas != null)
                {
                    int count = Count(MapUiAccess.GetLeftScreens(mfd)) + Count(MapUiAccess.GetRightScreens(mfd));
                    var size = MfdLayout.CanvasSize(canvas);

                    if (count != screenCount || size != canvasSize)
                    {
                        MfdRailPatch.OnStructureChanged(map);
                        screenCount = count;
                        canvasSize = size;
                    }
                    MfdRailPatch.Reconcile();
                    VanillaMfdRebuild.Tick();
                    MfdMapFooter.Tick();
                    MapUiAccess.HideNativeFeed();
                }
            }

            MfdTerrainRelief.Tick();
            MfdMapInteractions.Tick(SceneSingleton<DynamicMap>.i);
            MfdNewsTicker.Tick();
        }
        private static int Count(System.Collections.Generic.List<MFDScreen> screens)
        {
            int count = 0;
            if (screens != null) foreach (var screen in screens) if (screen != null) count++;
            return count;
        }
        public void ResetForScene()
        {
            MfdRailPatch.Reset();
            MfdTerrainRelief.Reset();
            MfdMapInteractions.Reset();
            MfdNewsTicker.Reset();
            MapUiAccess.RestoreNativeFeed();
            MapCursor.Reset();
            MapUiPointer.ResetFloating();
            nextRefresh = 0f;
            screenCount = -1;
            canvasSize = Vector2.zero;
            mapWasMaximized = false;
        }
        private void OnDestroy() => ResetForScene();
    }
}
