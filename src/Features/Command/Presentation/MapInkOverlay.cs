using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal abstract class MapInkOverlay<TGraphic> : MonoBehaviour, ISceneService where TGraphic : MaskableGraphic
{
    protected CommandSettings settings;
    protected DynamicMap dynamicMap;
    protected TGraphic graphic;
    private bool initialized;

    protected abstract string RootName { get; }

    protected abstract bool Wanted { get; }

    /// <summary>What the ink hangs on: the flat map picture, which the relief chart covers.</summary>
    protected virtual Transform Host => dynamicMap.mapImage.transform;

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
        if (settings == null || !settings.Enabled.Value || !MissionProfile.AllowsModule("command"))
        {
            SetShown(false);
            return;
        }
        if (graphic == null) initialized = false; // a chart that closes takes the ink on it along
        if (!initialized && DynamicMap.mapMaximized) TryInitialize();
        if (!initialized || dynamicMap == null || dynamicMap.mapImage == null)
        {
            SetShown(false);
            return;
        }

        bool shown = DynamicMap.mapMaximized && Wanted;
        SetShown(shown);
        if (!shown) return;
        if (graphic.transform.parent != Host)
            MapUiAccess.AttachInk((RectTransform)graphic.transform, dynamicMap, Host);
        Tick();
    }

    protected virtual void Tick() { }

    private void TryInitialize()
    {
        dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || dynamicMap.mapImage == null) return;
        var root = new GameObject(RootName, typeof(RectTransform), typeof(TGraphic));
        MapUiAccess.AttachInk((RectTransform)root.transform, dynamicMap, Host);
        AvLay.Nest((RectTransform)root.transform, false);
        graphic = root.GetComponent<TGraphic>();
        graphic.raycastTarget = false;
        initialized = true;
    }

    protected virtual void SetShown(bool visible)
    {
        if (graphic != null && graphic.gameObject.activeSelf != visible) graphic.gameObject.SetActive(visible);
    }
}
