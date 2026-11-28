using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation
{
    internal abstract class MapInkOverlay<TGraphic> : MonoBehaviour, ISceneService where TGraphic : MaskableGraphic
    {
        protected CommandSettings settings;
        protected DynamicMap dynamicMap;
        protected TGraphic graphic;
        private bool initialized;

        protected abstract string RootName { get; }

        protected abstract bool Wanted { get; }

        public bool Available => initialized && dynamicMap != null;

        public void Configure(CommandSettings config) => settings = config;

        public virtual void ResetForScene()
        {
            if (graphic != null) Destroy(graphic.gameObject);
            graphic = null;
            dynamicMap = null;
            initialized = false;
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            if (settings == null || !settings.Enabled.Value)
            {
                SetShown(false);
                return;
            }
            if (!initialized && DynamicMap.mapMaximized) TryInitialize();
            if (!initialized || dynamicMap == null || dynamicMap.mapImage == null)
            {
                SetShown(false);
                return;
            }

            bool shown = DynamicMap.mapMaximized && Wanted;
            SetShown(shown);
            if (!shown) return;
            if (graphic.transform.parent != dynamicMap.mapImage.transform)
                MapUiAccess.AttachInk((RectTransform)graphic.transform, dynamicMap);
            Tick();
        }

        protected virtual void Tick() { }

        private void TryInitialize()
        {
            dynamicMap = SceneSingleton<DynamicMap>.i;
            if (dynamicMap == null || dynamicMap.mapImage == null) return;
            var root = new GameObject(RootName, typeof(RectTransform), typeof(TGraphic));
            MapUiAccess.AttachInk((RectTransform)root.transform, dynamicMap);
            graphic = root.GetComponent<TGraphic>();
            graphic.raycastTarget = false;
            initialized = true;
        }

        protected virtual void SetShown(bool visible)
        {
            if (graphic != null && graphic.gameObject.activeSelf != visible) graphic.gameObject.SetActive(visible);
        }
    }
}
