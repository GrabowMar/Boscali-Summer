using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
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
                    var again = new Binding(screen, old.View.transform);
                    again.Attach(old.View, old.Presenter);
                    bindings.Add(screen, again);
                    old.Presenter.Refresh(force: true);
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
                if (binding.Screen == null || !binding.Screen.isActive) continue;
                binding.Presenter.Refresh(force: false, now);
            }
        }

        public static bool IsHosted(MFDScreen screen) =>
            screen != null && bindings.ContainsKey(screen);

#if !PUBLIC_RELEASE

        internal static AvConsole ConsoleForAutomation(VanillaMfdPanelId id)
        {
            foreach (Binding binding in bindings.Values)
                if (binding.Presenter != null && binding.Presenter.Id == id) return binding.Presenter.ConsoleForAutomation;
            return null;
        }

        internal static bool JobCardForAutomation(int index, bool act)
        {
            foreach (Binding binding in bindings.Values)
                if (binding.Presenter is MissionPresenter mission) return mission.PickForAutomation(index, act);
            return false;
        }
#endif

        public static void Restore()
        {
            foreach (Binding binding in bindings.Values)
            {
                binding.Restore(keepView: true);
                if (binding.Screen != null && binding.View != null) parked[binding.Screen] = binding;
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
            InfoPanel_Faction faction = screen.GetComponent<InfoPanel_Faction>();
            if (faction != null)
            {
                if (faction.selectFaction == InfoPanel_Faction.SelectFaction.Other &&
                    FactionMfdMergePatch.Screen != null) return null;
                return new FactionPresenter(screen, faction, FactionMfdMergePatch.Other,
                    VanillaMfdPanelId.Bdf);
            }

            MapOptions map = screen.GetComponent<MapOptions>();
            if (map != null) return new MapPresenter(screen, map);

            TargetListSelector target = screen.GetComponent<TargetListSelector>();
            if (target != null) return new TargetPresenter(screen, target);

            ObjectiveInfoList mission = screen.GetComponent<ObjectiveInfoList>();
            if (mission != null) return screen.isActive ? new MissionPresenter(screen) : null;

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
            private readonly List<BehaviourState> layoutDrivers = new List<BehaviourState>();
            private readonly List<GraphicState> externalGraphics = new List<GraphicState>();
            private readonly List<SelectableState> externalSelectables = new List<SelectableState>();
            private readonly Transform ownView;

            public readonly MFDScreen Screen;
            public GameObject View;
            public Presenter Presenter;

            public Binding(MFDScreen screen, Transform ownView = null)
            {
                Screen = screen;
                this.ownView = ownView;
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

                rootImage = screen.GetComponent<Image>();
                if (rootImage != null)
                {
                    rootImageColor = rootImage.color;
                    rootImageRaycast = rootImage.raycastTarget;

                    rootImage.color = Color.clear;
                    rootImage.raycastTarget = false;
                }

                CaptureAndDisable(screen.GetComponents<ContentSizeFitter>());
                CaptureAndDisable(screen.GetComponents<AspectRatioFitter>());

                CaptureAndDisable(screen.GetComponents<LayoutGroup>());
                CaptureAndMuteExternalChrome(screen);
            }

            public void Attach(GameObject view, Presenter presenter)
            {
                View = view;
                Presenter = presenter;
                Screen.displayPanel = view;
                view.SetActive(Screen.isActive);
            }

            public void Restore(bool keepView = false)
            {
                if (Screen != null)
                {
                    if (Screen.displayPanel == View) Screen.displayPanel = originalDisplay;

                    if (rootImage != null)
                    {
                        rootImage.color = rootImageColor;
                        rootImage.raycastTarget = rootImageRaycast;

                        rootImage.enabled = Screen.isActive;
                    }

                    for (int i = 0; i < layoutDrivers.Count; i++) layoutDrivers[i].Restore();
                    for (int i = 0; i < externalGraphics.Count; i++) externalGraphics[i].Restore();
                    for (int i = 0; i < externalSelectables.Count; i++) externalSelectables[i].Restore();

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
                    if (graphic == null || graphic == rootImage || graphic.transform.IsChildOf(source) || Own(graphic.transform)) continue;
                    externalGraphics.Add(new GraphicState(graphic));
                    graphic.color = Color.clear;
                    graphic.raycastTarget = false;
                }

                Selectable[] selectables = screen.GetComponentsInChildren<Selectable>(true);
                for (int i = 0; i < selectables.Length; i++)
                {
                    Selectable selectable = selectables[i];
                    if (selectable == null || selectable.transform.IsChildOf(source) || Own(selectable.transform)) continue;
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
            protected AvTabBar TabBar { get; private set; }
            internal AvConsole ConsoleForAutomation => Console;

            protected abstract (AvIcon Icon, string Label)[] TabItems { get; }

            protected virtual string[] TabTips => null;

            public void Build(RectTransform root)
            {
                (AvIcon Icon, string Label)[] tabs = TabItems ?? Array.Empty<(AvIcon, string)>();
                int pageCount = Mathf.Max(1, tabs.Length);
                string key = VanillaMfdPanelCatalog.Label(Id);
                Console = AvConsole.Build(root, key, MfdRailCatalog.For(key).Name ?? key, pageCount,
                    root.rect.width, root.rect.height);
                if (tabs.Length > 1)
                {
                    TabBar = Console.Tabs(tabs);
                    var hints = new string[tabs.Length];
                    string[] custom = TabTips;
                    for (int i = 0; i < hints.Length; i++)
                        hints[i] = custom != null && i < custom.Length && !string.IsNullOrEmpty(custom[i])
                            ? custom[i] : "Open the " + tabs[i].Label.ToLowerInvariant() + " page.";
                    TabHelp.Apply(TabBar, hints);
                }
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
                    Console.Footer.Set("NATIVE ADAPTER ERROR — " + e.GetType().Name, AvState.Danger);
                    Plugin.Logger.LogWarning("MFD " + VanillaMfdPanelCatalog.Label(Id) +
                                             " refresh failed: " + e.Message);
                }
            }

            protected abstract void BuildContent();
            protected abstract void RefreshContent();
            protected abstract string AmbientStatus();

            protected virtual void OnPageChanged(int index) { }

            protected AvFlow CreatePage() => Console.Page(nextPage++);

            protected void SetSelectedTab(int index) => Console.SetPage(index);

            protected void RequestRefresh()
            {
                nextRefresh = 0f;
                Refresh(force: true);
            }

            protected void UpdateStatus(string ambient)
            {
                string prompt = MapPicker.Prompt;
                if (!string.IsNullOrEmpty(prompt)) { Console.Footer.Set(prompt, AvState.Caution); return; }
                Console.Footer.Set(ambient ?? "READY", AvState.Inert);
            }
        }

        private static int CountEnabled(List<HUDOptions_ToggleButton> sources)
        {
            if (sources == null) return 0;
            int count = 0;
            for (int i = 0; i < sources.Count; i++)
                if (sources[i] != null && sources[i].status) count++;
            return count;
        }

        private static string NativeCategoryLabel(HUDOptions_Category category, int fallback)
        {
            if (category != null)
            {
                if (category.listUnitTypes != null && category.listUnitTypes.Count > 0 && category.listUnitTypes[0] != null)
                {
                    switch (category.listUnitTypes[0].GetType().Name)
                    {
                        case "AircraftDefinition": return "AIRCRAFT";
                        case "MissileDefinition": return "MISSILES";
                        case "VehicleDefinition": return "VEHICLES";
                        case "BuildingDefinition": return "BUILDINGS";
                        case "ShipDefinition": return "SHIPS";
                    }
                }
                if (category.context == HUDOptions_Category.ButtonContext.FRIENDLY) return "FRIENDLY";
                if (category.context == HUDOptions_Category.ButtonContext.HOSTILE) return "ENEMY";
                if (category.label != null && !string.IsNullOrEmpty(category.label.text))
                    return category.label.text.ToUpperInvariant();
            }
            return fallback == 0 ? "FRIENDLY" : fallback == 1 ? "ENEMY" : "CATEGORY " + (fallback + 1);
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
}
