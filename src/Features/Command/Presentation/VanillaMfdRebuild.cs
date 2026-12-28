using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The main part of the stock page rebuild: puts a redrawn page over the game's own map, target, mission, HUD or faction
/// page, refreshes the open one, and gives the original back.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    private const float RefreshInterval = 0.15f;

    private static readonly Dictionary<MFDScreen, Binding> bindings =
        new Dictionary<MFDScreen, Binding>();

    private static readonly Dictionary<MFDScreen, Binding> parked =
        new Dictionary<MFDScreen, Binding>();

    public static bool TryApply(MFDScreen screen)
    {
        if (screen == null || bindings.ContainsKey(screen)) return false;
        if (screen.displayPanel == null) return false;

        if (parked.TryGetValue(screen, out Binding old))
        {
            parked.Remove(screen);
            if (old.View != null)
            {
                old.Reapply();
                bindings.Add(screen, old);
                old.Presenter?.OnRestored();
                old.Presenter?.Refresh(force: true);
                return true;
            }
        }

        Presenter presenter = CreatePresenter(screen);
        if (presenter == null) return false;

        Binding binding = null;
        try
        {
            binding = new Binding(screen);
            RectTransform view = BuildViewRoot(screen.transform, presenter.Id);

            binding.Attach(view.gameObject, presenter);
            presenter.Build(view);
            bindings.Add(screen, binding);
            presenter.Refresh(force: true);
            return true;
        }
        catch (Exception e)
        {
            binding?.Restore();
            Plugin.Logger.LogWarning("MFD replacement " + screen.name + " failed: " + e.Message);
            return false;
        }
    }

    public static void OnShown(MFDScreen screen)
    {
        if (screen != null && bindings.TryGetValue(screen, out Binding binding))
            binding.Presenter.Refresh(force: true);
    }

    public static void Tick()
    {
        float now = Time.unscaledTime;
        foreach (Binding binding in bindings.Values)
        {
            if (binding.Screen == null || !binding.Screen.isActive)
                continue;
            binding.Presenter.Refresh(force: false, now);
        }
    }

    public static bool IsHosted(MFDScreen screen) =>
        screen != null && bindings.ContainsKey(screen);

    public static void Restore()
    {
        foreach (Binding binding in bindings.Values)
        {
            // Leaving a mission with the map open destroys the page first; what it would tidy up is gone as well.
            if (binding.View != null) binding.Presenter?.OnParked();
            binding.Restore(keepView: true);
            if (binding.Screen != null && binding.View != null)
            {
                if (parked.TryGetValue(binding.Screen, out Binding previous) && previous != binding && previous.View != null)
                    UnityEngine.Object.Destroy(previous.View);
                parked[binding.Screen] = binding;
            }
        }
        bindings.Clear();
    }

    public static void Reset()
    {
        Restore();
        foreach (Binding binding in parked.Values)
            if (binding.View != null) UnityEngine.Object.Destroy(binding.View);
        parked.Clear();
    }

    private static Presenter CreatePresenter(MFDScreen screen)
    {
        if (screen.TryGetComponent<InfoPanel_Faction>(out var faction))
        {
            if (faction.selectFaction == InfoPanel_Faction.SelectFaction.Other &&
                FactionMfdMergePatch.Screen != null) return null;
            return new FactionPresenter(screen, faction, FactionMfdMergePatch.Other,
                VanillaMfdPanelId.Bdf);
        }

        if (screen.TryGetComponent<MapOptions>(out var map)) return new MapPresenter(screen, map);

        if (screen.TryGetComponent<TargetListSelector>(out var target)) return new TargetPresenter(screen, target);

        if (screen.TryGetComponent<ObjectiveInfoList>(out var mission)) return new MissionPresenter(screen);

        if (screen.TryGetComponent<HUDOptions>(out var hud)) return new HudPresenter(screen, hud);
        HUDOptions childHud = screen.GetComponentInChildren<HUDOptions>(true);
        if (childHud != null) return new HudPresenter(screen, childHud);
        HUDOptions globalHud = SceneSingleton<HUDOptions>.i;
        if ((globalHud != null && globalHud.screen == screen) ||
            string.Equals(screen.shortName, "HUD", StringComparison.OrdinalIgnoreCase))
            return new HudPresenter(screen, globalHud);

        return null;
    }

    private static RectTransform BuildViewRoot(Transform parent, VanillaMfdPanelId id)
    {
        var go = new GameObject("NOAvionics." + VanillaMfdPanelCatalog.Label(id), typeof(RectTransform));
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, worldPositionStays: false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = Vector2.zero;
        float height = AvLay.BayHeight(parent);
        rt.sizeDelta = new Vector2(AvTokens.PanelWidth, height);
        rt.localScale = Vector3.one;
        rt.SetAsLastSibling();

        return rt;
    }

    private sealed class Binding
    {
        private readonly GameObject originalDisplay;
        private readonly CanvasGroup originalGroup;
        private readonly bool addedGroup;
        private readonly float groupAlpha;
        private readonly bool groupInteractable;
        private readonly bool groupBlocksRaycasts;
        private readonly bool groupIgnoreParentGroups;
        private readonly Image rootImage;
        private readonly Color rootImageColor;
        private readonly bool rootImageRaycast;
        private readonly bool rootImageEnabled;
        private readonly List<BehaviourState> layoutDrivers = new List<BehaviourState>();
        private readonly List<GraphicState> externalGraphics = new List<GraphicState>();
        private readonly List<SelectableState> externalSelectables = new List<SelectableState>();
        private readonly Transform ownView;
        private readonly bool wasAircraftOnly;
        private Canvas hiddenCanvas;

        public readonly MFDScreen Screen;
        public GameObject View;
        public Presenter Presenter;

        public Binding(MFDScreen screen, Transform ownView = null)
        {
            Screen = screen;
            this.ownView = ownView;
            wasAircraftOnly = screen.aircraftOnly;
            originalDisplay = screen.displayPanel;

            originalGroup = originalDisplay.GetComponent<CanvasGroup>();
            if (originalGroup == null)
            {
                originalGroup = originalDisplay.AddComponent<CanvasGroup>();
                addedGroup = true;
            }
            else
            {
                groupAlpha = originalGroup.alpha;
                groupInteractable = originalGroup.interactable;
                groupBlocksRaycasts = originalGroup.blocksRaycasts;
                groupIgnoreParentGroups = originalGroup.ignoreParentGroups;
            }

            originalDisplay.SetActive(true);
            originalGroup.alpha = 0f;
            originalGroup.interactable = false;
            originalGroup.blocksRaycasts = false;
            IsolateHidden();

            rootImage = screen.GetComponent<Image>();
            if (rootImage != null)
            {
                rootImageColor = rootImage.color;
                rootImageRaycast = rootImage.raycastTarget;
                rootImageEnabled = rootImage.enabled;

                rootImage.color = Color.clear;
                rootImage.raycastTarget = false;
            }

            CaptureAndDisable(screen.GetComponents<ContentSizeFitter>());
            CaptureAndDisable(screen.GetComponents<AspectRatioFitter>());

            CaptureAndDisable(screen.GetComponents<LayoutGroup>());
            CaptureAndMuteExternalChrome(screen);
        }

        public void Reapply()
        {
            if (Screen == null) return;
            if (originalDisplay != null) originalDisplay.SetActive(true);
            if (originalGroup != null)
            {
                originalGroup.alpha = 0f;
                originalGroup.interactable = false;
                originalGroup.blocksRaycasts = false;
            }
            IsolateHidden();
            if (rootImage != null)
            {
                rootImage.color = Color.clear;
                rootImage.raycastTarget = false;
                rootImage.enabled = rootImageEnabled;
            }
            for (int i = 0; i < layoutDrivers.Count; i++) layoutDrivers[i].Disable();
            for (int i = 0; i < externalGraphics.Count; i++) externalGraphics[i].Mute();
            for (int i = 0; i < externalSelectables.Count; i++) externalSelectables[i].Mute();
            if (Presenter != null && Presenter.Id == VanillaMfdPanelId.Hud) Screen.aircraftOnly = false;
            if (View != null)
            {
                Screen.displayPanel = View;
                AvBind.Active(View, Screen.isActive);
            }
        }

        public void Attach(GameObject view, Presenter presenter)
        {
            View = view;
            Presenter = presenter;
            if (presenter != null && presenter.Id == VanillaMfdPanelId.Hud) Screen.aircraftOnly = false;
            Screen.displayPanel = view;
            view.SetActive(Screen.isActive);
        }

        public void Restore(bool keepView = false)
        {
            if (Screen != null)
            {
                Screen.aircraftOnly = wasAircraftOnly;
                if (Screen.displayPanel == View) Screen.displayPanel = originalDisplay;

                if (rootImage != null)
                {
                    rootImage.color = rootImageColor;
                    rootImage.raycastTarget = rootImageRaycast;
                    rootImage.enabled = rootImageEnabled || Screen.isActive;
                }

                for (int i = 0; i < layoutDrivers.Count; i++) layoutDrivers[i].Restore();
                for (int i = 0; i < externalGraphics.Count; i++) externalGraphics[i].Restore();
                for (int i = 0; i < externalSelectables.Count; i++) externalSelectables[i].Restore();
                // Immediate: a Reapply in the same frame must not find the dying canvas and skip isolation.
                if (hiddenCanvas != null) UnityEngine.Object.DestroyImmediate(hiddenCanvas);
                hiddenCanvas = null;

                if (originalGroup != null)
                {
                    if (addedGroup && !keepView)
                    {
                        UnityEngine.Object.Destroy(originalGroup);
                    }
                    else if (addedGroup)
                    {
                        originalGroup.alpha = 1f;
                        originalGroup.interactable = true;
                        originalGroup.blocksRaycasts = true;
                        originalGroup.ignoreParentGroups = false;
                    }
                    else
                    {
                        originalGroup.alpha = groupAlpha;
                        originalGroup.interactable = groupInteractable;
                        originalGroup.blocksRaycasts = groupBlocksRaycasts;
                        originalGroup.ignoreParentGroups = groupIgnoreParentGroups;
                    }
                }

                if (originalDisplay != null) originalDisplay.SetActive(Screen.isActive);
            }

            if (keepView && View != null) { View.SetActive(false); return; }
            if (View != null) UnityEngine.Object.Destroy(View);
            View = null;
        }

        // The hidden original stays active so its scripts keep the data fresh. Its own sorting canvas takes its
        // graphics out of the dock's RectMask2D (~340 culled per frame) and keeps their rebuilds off the console canvas.
        private void IsolateHidden()
        {
            if (originalDisplay == null || hiddenCanvas != null || originalDisplay.GetComponent<Canvas>() != null) return;
            hiddenCanvas = originalDisplay.AddComponent<Canvas>();
            hiddenCanvas.overrideSorting = true;
        }

        private void CaptureAndDisable(Behaviour[] drivers)
        {
            if (drivers == null) return;
            for (int i = 0; i < drivers.Length; i++)
            {
                Behaviour driver = drivers[i];
                if (driver == null || !driver.enabled) continue;
                layoutDrivers.Add(new BehaviourState(driver));
                driver.enabled = false;
            }
        }

        private void CaptureAndMuteExternalChrome(MFDScreen screen)
        {
            Transform source = originalDisplay == null ? null : originalDisplay.transform;
            if (source == null) return;

            Graphic[] graphics = screen.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic graphic = graphics[i];
                if (graphic == null || graphic == rootImage || graphic.transform.IsChildOf(source) || Own(graphic.transform) ||
                    graphic.gameObject.name.StartsWith("NOAvionics.", StringComparison.Ordinal)) continue;
                externalGraphics.Add(new GraphicState(graphic));
                graphic.color = Color.clear;
                graphic.raycastTarget = false;
            }

            Selectable[] selectables = screen.GetComponentsInChildren<Selectable>(true);
            for (int i = 0; i < selectables.Length; i++)
            {
                Selectable selectable = selectables[i];
                if (selectable == null || selectable.transform.IsChildOf(source) || Own(selectable.transform) ||
                    selectable.gameObject.name.StartsWith("NOAvionics.", StringComparison.Ordinal)) continue;
                externalSelectables.Add(new SelectableState(selectable));
                selectable.interactable = false;
            }
        }

        private bool Own(Transform t) => ownView != null && t.IsChildOf(ownView);
    }

    private sealed class BehaviourState
    {
        private readonly Behaviour behaviour;
        private readonly bool enabled;

        public BehaviourState(Behaviour behaviour)
        {
            this.behaviour = behaviour;
            enabled = behaviour.enabled;
        }

        public void Disable()
        {
            if (behaviour != null) behaviour.enabled = false;
        }

        public void Restore()
        {
            if (behaviour != null) behaviour.enabled = enabled;
        }
    }

    private sealed class GraphicState
    {
        private readonly Graphic graphic;
        private readonly Color color;
        private readonly bool raycastTarget;

        public GraphicState(Graphic graphic)
        {
            this.graphic = graphic;
            color = graphic.color;
            raycastTarget = graphic.raycastTarget;
        }

        public void Mute()
        {
            if (graphic == null) return;
            graphic.color = Color.clear;
            graphic.raycastTarget = false;
        }

        public void Restore()
        {
            if (graphic == null) return;
            graphic.color = color;
            graphic.raycastTarget = raycastTarget;
        }
    }

    private sealed class SelectableState
    {
        private readonly Selectable selectable;
        private readonly bool interactable;

        public SelectableState(Selectable selectable)
        {
            this.selectable = selectable;
            interactable = selectable.interactable;
        }

        public void Mute()
        {
            if (selectable != null) selectable.interactable = false;
        }

        public void Restore()
        {
            if (selectable != null) selectable.interactable = interactable;
        }
    }

    private abstract class Presenter
    {
        private float nextRefresh;
        private int nextPage;

        protected Presenter(MFDScreen screen, VanillaMfdPanelId id)
        {
            Screen = screen;
            Id = id;
        }

        protected readonly MFDScreen Screen;
        public readonly VanillaMfdPanelId Id;
        protected AvConsole Console { get; private set; }

        protected abstract (AvIcon Icon, string Label)[] TabItems { get; }

        public void Build(RectTransform root)
        {
            (AvIcon Icon, string Label)[] tabs = TabItems ?? Array.Empty<(AvIcon, string)>();
            int pageCount = Mathf.Max(1, tabs.Length);
            string key = VanillaMfdPanelCatalog.Label(Id);
            Console = AvConsole.Build(root, key, MfdRailCatalog.For(key).Name ?? key, pageCount,
                root.rect.width, root.rect.height);
            if (tabs.Length > 1) Console.Tabs(tabs);
            Console.PageChanged += OnPageChanged;
            BuildContent();
            Console.Finish();
        }

        public void Refresh(bool force, float now = 0f)
        {
            if (Screen == null) return;
            if (!force)
            {
                if (now <= 0f) now = Time.unscaledTime;
                if (now < nextRefresh) return;
            }

            nextRefresh = Time.unscaledTime + RefreshInterval;
            try
            {
                RefreshContent();
                UpdateStatus(AmbientStatus());
            }
            catch (Exception e)
            {
                Console.Footer.Set(MfdStrings.Navigation.NativeAdapterError(e.GetType().Name), AvState.Danger);
                ModLog.WarnOnce("Command.MfdRefresh." + VanillaMfdPanelCatalog.Label(Id), e);
            }
        }

        protected abstract void BuildContent();
        protected abstract void RefreshContent();
        protected abstract string AmbientStatus();

        protected virtual void OnPageChanged(int index) { }
        public virtual void OnParked() { }
        public virtual void OnRestored() { }

        protected AvFlow CreatePage() => Console.Page(nextPage++);

        protected void RequestRefresh()
        {
            nextRefresh = 0f;
            Refresh(force: true);
        }

        protected void UpdateStatus(string ambient)
        {
            string prompt = MapPicker.Prompt;
            if (!string.IsNullOrEmpty(prompt)) { Console.Footer.Set(prompt, AvState.Caution); return; }
            Console.Footer.Set(ambient ?? "", AvState.Inert);
        }
    }

    private static int CountEnabled<T>(List<T> sources, Func<T, bool> isEnabled)
    {
        if (sources == null || isEnabled == null) return 0;
        int count = 0;
        for (int i = 0; i < sources.Count; i++)
            if (sources[i] != null && isEnabled(sources[i])) count++;
        return count;
    }

    private static string NativeLabel(MonoBehaviour source, string fallback)
    {
        if (source == null) return fallback;

        TMP_Text[] labels = source.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] != null && !string.IsNullOrEmpty(labels[i].text))
                return labels[i].text.Replace("\n", " ").ToUpperInvariant();
        }

        string name = source.gameObject.name;
        const string itemPrefix = "Item_";
        if (name.StartsWith(itemPrefix, StringComparison.OrdinalIgnoreCase))
            name = name.Substring(itemPrefix.Length);
        return string.IsNullOrEmpty(name) ? fallback : name.Replace("_", " ").ToUpperInvariant();
    }
}
