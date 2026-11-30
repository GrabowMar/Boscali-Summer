using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Events.Configuration;
using BoscaliSummer.Features.Events.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Events.Presentation
{
    internal sealed class SuperEventAlert : MonoBehaviour, ISceneService
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const float Top = 38f;
        private const float Body = 110f;
        private const float Height = Body + 40f;
        private const float FadeInSeconds = 0.18f;
        private const float FadeOutSeconds = 0.28f;

        private EventsSettings settings;
        private EventsManager events;
        private ActiveEventView activeView;
        internal CabinetDispatch Cabinet;
        private CabinetCard activeCabinet;
        private int shownCabinetSerial = int.MinValue;

        private GameObject root;
        private CanvasGroup group;
        private EventAlertTone tone;
        private RectTransform expandedPanel;
        private AvFx expandedFx;
        private EventsMfdPanel.EventPlateArt plate;
        private TMP_Text stamp;
        private TMP_Text target;
        private TMP_Text eyebrow;
        private TMP_Text title;
        private TMP_Text scope;
        private TMP_Text impact;
        private TMP_Text flavor;
        private TMP_Text nextOrder;
        private TMP_Text clock;
        private TMP_Text effectLabel, nextLabel;
        private AvHazardGraphic onAir;
        private AvControl expandedAction;

        private int shownSerial;
        private int lastOrderSecond = -1;
        private float openedAt;
        private float closeAt;
        private float duration;
        private float targetAlpha;
        private float layoutWidth;
        private float layoutOffset;
        private bool failed;
        private bool pictures;

        public void Configure(EventsSettings config, EventsManager manager)
        {
            settings = config;
            EventArtCache.Configure(config);
            events = manager;
        }

        public void ResetForScene()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            group = null;
            tone = null;
            activeView = null;
            activeCabinet = null;
            shownCabinetSerial = int.MinValue;
            expandedPanel = null;
            expandedFx = null;
            plate = null;
            stamp = target = eyebrow = title = scope = impact = flavor = nextOrder = clock = null;
            effectLabel = nextLabel = null;
            onAir = null;
            expandedAction = null;
            shownSerial = 0;
            lastOrderSecond = -1;
            openedAt = closeAt = duration = targetAlpha = 0f;
            failed = false;
            EventArtCache.Clear();
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            bool live = settings != null && events != null &&
                        settings.Enabled.Value && settings.AlertsEnabled.Value;
            bool super = live && events.Current != null && events.Current.IsSuper;
            bool waiting = live && Cabinet != null && Cabinet.Waiting;
            if ((activeCabinet != null && (!waiting || activeCabinet.Serial != shownCabinetSerial)) ||
                (activeView != null && !super))
                Dismiss();

            bool presenting = (activeView != null || activeCabinet != null) && targetAlpha > 0f && Time.unscaledTime < closeAt;
            if (DynamicMap.mapMaximized && !presenting)
            {
                if (waiting && Cabinet.Card.Serial != shownCabinetSerial)
                {
                    shownCabinetSerial = Cabinet.Card.Serial;
                    ShowCabinet(Cabinet.Card);
                }
                else if (super && events.SuperSerial != shownSerial)
                {
                    shownSerial = events.SuperSerial;
                    Show(events.Current);
                }
            }

            if (root != null && !DynamicMap.mapMaximized)
                root.SetActive(false);
            else if (root != null && !root.activeSelf && (activeView != null || activeCabinet != null) &&
                     targetAlpha > 0f && Time.unscaledTime < closeAt)
                root.SetActive(true);
            if (root != null && root.activeSelf) Tick();
        }

        private void Show(ActiveEventView view)
        {
            if (view == null || !BeginDispatch()) return;
            activeView = view;
            activeCabinet = null;
            expandedAction.Label = "DISMISS";
            expandedAction.SetIcon(AvIcon.X);
            effectLabel.text = "BATTLEFIELD EFFECT";
            nextLabel.text = "NEXT ORDER";

            AvState state = view.EffectSummary.StartsWith('-') ? AvState.Ready : AvState.Danger;
            Color ink = AvStyleHost.FuiColor(AvStates.Class(state), AvTheme.RailDanger);

            stamp.text = "SUPEREVENT / " + view.Category;
            target.text = view.Target;
            eyebrow.text = AvStates.Glyph(AvState.Danger) + "SUPER // LIVE";
            title.text = view.Title.ToUpperInvariant();
            scope.text = "TARGET // " + view.Target.ToUpperInvariant();
            impact.text = view.EffectSummary;
            impact.color = ink;
            flavor.text = view.FlavorText;

            BindPictures();
            UpdateNextOrder(MissionTime());
            Plugin.Logger?.LogInfo("[Events] Superevent dispatch shown: " + view.Title + ".");
        }

        private bool BeginDispatch()
        {
            if (failed || root == null && !TryBuild()) return false;
            root.SetActive(true);
            openedAt = Time.unscaledTime;
            duration = Mathf.Clamp(settings?.AlertSeconds.Value ?? 20f, 8f, 60f);
            closeAt = openedAt + duration;
            targetAlpha = 1f;
            lastOrderSecond = -1;
            if (expandedFx != null) expandedFx.Play(AvFxKind.Dissolve, 0.8f, 6f);
            tone?.Play();
            return true;
        }

        private void ShowCabinet(CabinetCard card)
        {
            if (!BeginDispatch()) return;
            activeView = null;
            activeCabinet = card;
            Color ink = AvTheme.RailCaution;
            stamp.text = "CABINET DECISION";
            target.text = card.Kicker;
            eyebrow.text = "DECISION // PENDING";
            title.text = card.Title.ToUpperInvariant();
            scope.text = "ANY PILOT MAY ANSWER";
            impact.text = "OPEN EVN > DISPATCH";
            impact.color = ink;
            flavor.text = card.Text;
            expandedAction.Label = "OPEN EVN";
            expandedAction.SetIcon(AvIcon.ChevronRight);
            effectLabel.text = "YOUR RESPONSE";
            nextLabel.text = "CABINET ACTION";
            BindPictures();
            UpdateNextOrder(MissionTime());
        }

        private void Dismiss()
        {
            targetAlpha = 0f;
            if (root == null || !root.activeSelf) { activeView = null; activeCabinet = null; }
        }

        private void BindPictures()
        {
            pictures = EventArtCache.PicturesEnabled;
            if (activeCabinet != null)
            {
                Sprite art = EventArtCache.Get(activeCabinet.ArtKey, "tier_medium");
                plate.Bind(art, AvIcon.Flag, AvTheme.RailCaution);
                plate.Layout(plate.Root.rect.width, plate.Root.rect.height);
                return;
            }
            if (activeView == null) return;
            AvState state = activeView.EffectSummary.StartsWith('-') ? AvState.Ready : AvState.Danger;
            Color ink = AvStyleHost.FuiColor(AvStates.Class(state), AvTheme.RailDanger);
            Sprite poster = EventArtCache.Get(activeView.IconKey, "tier_super");
            AvIcon icon = EventsMfdPanel.CategoryIcon(activeView.Category);
            plate.Bind(poster, icon, ink);
            plate.Layout(plate.Root.rect.width, plate.Root.rect.height);
        }

        private void Tick()
        {
            if (pictures != EventArtCache.PicturesEnabled) BindPictures();
            float now = Time.unscaledTime;
            if (now >= closeAt) targetAlpha = 0f;
            float fade = targetAlpha > group.alpha ? FadeInSeconds : FadeOutSeconds;
            group.alpha = Mathf.MoveTowards(group.alpha, targetAlpha, Time.unscaledDeltaTime / fade);
            if (targetAlpha <= 0f && group.alpha <= 0.01f)
            {
                root.SetActive(false);
                activeView = null;
                activeCabinet = null;
                return;
            }

            float remaining = Mathf.Max(0f, closeAt - now);
            float countdown = activeCabinet != null ? Mathf.Ceil(activeCabinet.SecondsLeft) : remaining;
            clock.text = (activeCabinet != null ? "ANSWER " : "ON AIR ") + AvNum.Clock(countdown);
            if (onAir != null) onAir.Value = duration > 0f ? Mathf.Clamp01(remaining / duration) : 0f;
            UpdateNextOrder(MissionTime());
        }

        private void UpdateNextOrder(float missionTime)
        {
            if (activeCabinet != null)
            {
                nextOrder.text = "OPEN EVN > DISPATCH  /  NO ANSWER: THE STAFF CHOOSES";
                return;
            }
            if (activeView == null || nextOrder == null) return;
            int elapsed = Mathf.Max(0, Mathf.FloorToInt(missionTime - activeView.StartedAtMissionTime));
            if (elapsed == lastOrderSecond) return;
            lastOrderSecond = elapsed;

            for (int i = 0; i < activeView.Steps.Count; i++)
            {
                ActiveEventStep step = activeView.Steps[i];
                if (step.AtSeconds <= elapsed) continue;
                nextOrder.text = "T-" + AvNum.Clock(step.AtSeconds - elapsed) + "   " + step.Label;
                return;
            }
            nextOrder.text = "NO MORE ORDERS";
        }

        private bool TryBuild()
        {
            try
            {
                Build();
                return root != null;
            }
            catch (Exception e)
            {
                failed = true;
                if (root != null) UnityEngine.Object.Destroy(root);
                root = null;
                Plugin.Logger?.LogError("Superevent dispatch unavailable: " + e);
                return false;
            }
        }

        private void Build()
        {
            if (Application.isBatchMode) throw new InvalidOperationException("headless");

            var host = new GameObject("BoscaliEvents.Dispatch",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            root = host;
            Canvas canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 29000;
            CanvasScaler scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            group = host.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = true;
            group.blocksRaycasts = true;

            float canvasWidth = Mathf.Max(ReferenceWidth,
                Screen.width / Mathf.Max(.01f, canvas.scaleFactor));
            layoutWidth = Mathf.Min(1260f, canvasWidth - 64f);

            float left = Mathf.Min(500f, Mathf.Max(24f, canvasWidth - layoutWidth - 160f));
            layoutOffset = left + layoutWidth * .5f - canvasWidth * .5f;

            BuildExpanded((RectTransform)host.transform);
            tone = new EventAlertTone(host.transform);
        }

        private void BuildExpanded(RectTransform screen)
        {
            float width = layoutWidth;
            float artWidth = Mathf.Clamp(width * .235f, 240f, 300f);
            float textX = artWidth + 20f;
            float textWidth = width - textX - 18f;
            float centreWidth = textWidth * .48f;
            float effectX = textX + centreWidth + 18f;
            float effectWidth = width - effectX - 18f;

            Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(0.99f);
            Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
            Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
            Color danger = AvStyleHost.FuiColor("danger", AvTheme.RailDanger);

            expandedPanel = Panel("MfdDispatch", screen, Top, width, Height);
            expandedPanel.anchoredPosition = new Vector2(layoutOffset, -Top);
            BoscaliSummer.Core.Ui.MapControlRects.Register(expandedPanel);
            AvFrame frame = AvFrame.Add(expandedPanel, "Frame", AvChamfer.Diagonal(6f));
            AvLay.Fill(frame.rectTransform);
            frame.Paint(ground, danger.WithAlpha(0.65f));
            expandedFx = AvFx.On(frame);

            plate = new EventsMfdPanel.EventPlateArt(expandedPanel, 34f);
            AvLay.Place(plate.Root, 0f, 0f, artWidth, Body);
            plate.Layout(artWidth, Body);

            Image stampBack = AvLay.Solid(expandedPanel, "StampBack", raised.WithAlpha(0.9f));
            AvLay.Place(stampBack.rectTransform, 0f, Body - 44f, artWidth, 44f);
            stamp = AvText.Make(expandedPanel, "Stamp", AvTextRole.Micro, "", TextAlignmentOptions.TopLeft);
            stamp.color = danger;
            AvLay.Place(stamp.rectTransform, 14f, Body - 40f, artWidth - 28f, 17f);
            target = AvText.Make(expandedPanel, "Target", AvTextRole.Micro, "", TextAlignmentOptions.TopLeft);
            target.color = ink;
            AvLay.Place(target.rectTransform, 14f, Body - 21f, artWidth - 28f, 17f);

            Image slab = AvLay.Solid(expandedPanel, "EyebrowSlab", EventsMfdPanel.SlabBack(AvState.Danger));
            AvLay.Place(slab.rectTransform, textX, 10f, Mathf.Min(centreWidth, 190f), 22f);
            eyebrow = AvText.Make(expandedPanel, "Eyebrow", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
            eyebrow.color = EventsMfdPanel.SlabInk();
            AvLay.Place(eyebrow.rectTransform, textX + 8f, 10f, Mathf.Min(centreWidth, 190f) - 12f, 22f);
            title = AvText.Make(expandedPanel, "Title", AvTextRole.Title, "", TextAlignmentOptions.TopLeft, true);
            AvText.Fit(title, true);
            title.color = ink;
            AvLay.Place(title.rectTransform, textX, 36f, centreWidth, 40f);
            Image rule = AvLay.Solid(expandedPanel, "Rule", dim.WithAlpha(.25f));
            AvLay.Place(rule.rectTransform, textX, 80f, centreWidth - 22f, 1f);
            scope = AvText.Make(expandedPanel, "Scope", AvTextRole.Micro, "", TextAlignmentOptions.TopLeft);
            scope.color = dim;
            AvLay.Place(scope.rectTransform, textX, 86f, centreWidth - 22f, 18f);

            Image divider = AvLay.Solid(expandedPanel, "Divider", dim.WithAlpha(.25f));
            AvLay.Place(divider.rectTransform, effectX - 10f, 10f, 1f, Body - 20f);
            effectLabel = AvText.Make(expandedPanel, "EffectLabel", AvTextRole.Micro, "BATTLEFIELD EFFECT", TextAlignmentOptions.TopLeft);
            effectLabel.color = dim;
            AvLay.Place(effectLabel.rectTransform, effectX, 10f, effectWidth, 17f);
            impact = AvText.Make(expandedPanel, "Impact", AvTextRole.Head, "", TextAlignmentOptions.TopLeft, true);
            AvLay.Place(impact.rectTransform, effectX, 28f, effectWidth, 28f);
            flavor = AvText.Make(expandedPanel, "Flavor", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, true);
            flavor.color = dim;
            AvLay.Place(flavor.rectTransform, effectX, 60f, effectWidth, Body - 64f);

            Image footer = AvLay.Solid(expandedPanel, "Footer", raised.WithAlpha(0.96f));
            AvLay.Place(footer.rectTransform, 0f, Body, width, 40f);
            nextLabel = AvText.Make(expandedPanel, "NextLabel", AvTextRole.Micro, "NEXT ORDER", TextAlignmentOptions.TopLeft);
            nextLabel.color = danger;
            AvLay.Place(nextLabel.rectTransform, 14f, Body + 6f, 150f, 14f);
            nextOrder = AvText.Make(expandedPanel, "NextOrder", AvTextRole.Data, "", TextAlignmentOptions.TopLeft);
            nextOrder.color = ink;
            AvLay.Place(nextOrder.rectTransform, 170f, Body + 6f, width - 475f, 24f);
            clock = AvText.Make(expandedPanel, "Clock", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft);
            clock.color = dim;
            AvLay.Place(clock.rectTransform, width - 291f, Body + 7f, 130f, 24f);

            var barGo = new GameObject("OnAir", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(expandedPanel, false);
            onAir = barGo.AddComponent<AvHazardGraphic>();
            onAir.raycastTarget = false;
            onAir.FillColor = danger;
            onAir.FrameColor = dim.WithAlpha(.4f);
            AvLay.Place(onAir.rectTransform, 14f, Body + 32f, width - 175f, 8f);
            expandedAction = AvControl.Make(expandedPanel, new AvControl.Spec("DISMISS", () =>
            {
                if (activeCabinet != null) AvConsole.Open("EVN", "DISPATCH");
                Dismiss();
            }, AvButtonStyle.Default, AvIcon.X));
            expandedAction.Help = "Open a cabinet request on EVN, or dismiss an event notice. Hiding a notice never answers a cabinet request or ends an event.";
            AvLay.Place(expandedAction.Rect, width - 145f, Body + 4f, 131f, 31f);
        }

        private static RectTransform Panel(string name, RectTransform screen, float top,
            float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(screen, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -top);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static float MissionTime() =>
            NetworkSceneSingleton<MissionManager>.i != null ? NetworkSceneSingleton<MissionManager>.i.MissionTime : 0f;
    }
}
