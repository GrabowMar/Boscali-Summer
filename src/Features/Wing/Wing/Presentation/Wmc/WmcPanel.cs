using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using CoreGameAccess = BoscaliSummer.Core.Game.GameAccess;
using MfdBezel = BoscaliSummer.Core.Game.MfdBezel;
using MfdPanelInstaller = BoscaliSummer.Core.Game.MfdPanelInstaller;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcPanel : IWingService
    {
        public static WmcPanel Instance { get; private set; }
        public string Name => "WMC";

        private readonly WmcContext context = new WmcContext();
        private readonly WmcMapOverlay overlay = new WmcMapOverlay();
        private readonly int[] headerKeys = { -1, -1, -1, -1 };
        private IWmcPage[] pages;
        private WmcTactical tactical;
        private WmcBehaviour behaviour;
        private WmcSupply supply;
        private int shownPage = -1;
        private readonly HashSet<int> pageFaults = new HashSet<int>();
        private MFDScreen screen;
        private Button bezelButton;
        private GameObject root;
        private RectTransform content;
        private AvConsole shell;
        private AvChip[] chips;
        private RectTransform[] hosts;
        private float nextAttempt, nextRefresh;
        private bool wasVisible;
        private bool gaveUp;

        public WmcPanel()
        {
            Instance = this;
            context.Map.Placed += overlay.Ping;
        }

        internal void ReleaseInstance()
        {
            context.Map.ReleaseActive();
            if (Instance == this) Instance = null;
        }

        public bool Visible => screen != null && screen.isActive && DynamicMap.mapMaximized;

        public bool CommandShowing => Visible && shell != null
            && ((shell.CurrentPage == WmcTabs.Roster && tactical != null && tactical.Sub != WmcTactical.SubRoute)
                || (shell.CurrentPage == WmcTabs.Behaviour && behaviour != null));

        public bool OrdersShowing => Visible && shell != null && shell.CurrentPage == WmcTabs.Roster && tactical != null && tactical.Sub == WmcTactical.SubOrders;
        public WmcContext Context => context;
        public WmcMapOverlay Overlay => overlay;
        public WmcTactical Tactical => tactical;

        public void Activate()
        {
            Reset();
            DynamicMap.onMapChanged -= overlay.Dirty;
            DynamicMap.onMapChanged += overlay.Dirty;
        }

        public void Deactivate()
        {
            DynamicMap.onMapChanged -= overlay.Dirty;
            Reset();
        }

        public void FixedTick(float dt)
        {
        }

        public void Tick(float dt)
        {
            WingMarkers.Tick(WingService.Instance);

            WmcNameField.TickAll();
            bool visible = Visible;
            if (wasVisible && !visible)
            {
                WmcNameField.BlurAny();
                tactical?.CloseWindows();
                shownPage = -1;
            }
            wasVisible = visible;
            bool enabled = !gaveUp && WingSettings.Instance.ShowWmc.Value && CoreGameAccess.MfdAvailable;
            if (!enabled)
            {
                if (screen != null && screen.isActive) screen.CloseScreen(screen.transform.localPosition);
                context.Map.Update(context, false);
                overlay.Hide();
                return;
            }
            if (screen == null)
            {
                if (Time.unscaledTime < nextAttempt) return;
                nextAttempt = Time.unscaledTime + 1f;
                TryInstall();
                return;
            }

            context.Map.Update(context, Visible);
            overlay.Tick(context, Visible);
            if (!Visible || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + WingFidelity.Interval(0.2f);
            Refresh();
        }

        public void Open()
        {
            if (gaveUp)
            {
                WingToast.Show("The WMC could not install on the map's bezel (see the log); orders stay on the radial menu");
                return;
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && !DynamicMap.mapMaximized) map.Maximize();
            if (screen != null && !screen.isActive && bezelButton != null) bezelButton.onClick.Invoke();
            nextRefresh = 0f;
        }

        public void Show(int tab)
        {
            if (shell == null || tab < 0 || tab >= WmcTabs.Labels.Length || pages[tab] == null) return;
            shell.SetPage(tab);
            nextRefresh = 0f;
        }

        private void Reset()
        {
            WmcNameField.BlurAny();
            tactical?.CloseWindows(true);
            BezelRegistry.Release(BezelRegistry.Wmc);
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            content = null;
            screen = null;
            bezelButton = null;
            shell = null;
            chips = null;
            hosts = null;
            pages = null;
            tactical = null;
            behaviour = null;
            supply = null;
            shownPage = -1;
            shownGuide = null;
            pageFaults.Clear();
            wasVisible = false;
            statusAlert = statusPrompt = statusAmbient = null;
            fitButton = null;
            fitStep = -1;
            for (int i = 0; i < headerKeys.Length; i++) headerKeys[i] = -1;
            context.Selection.Clear();
            context.Map.Disarm();
            PauseKeyHold.ReleaseAll();
            context.Draft.Clear();
            overlay.Destroy();
            WingMarkers.Reset();
            nextAttempt = nextRefresh = 0f;
            gaveUp = false;
        }

        private void TryInstall()
        {
            try
            {
                VirtualMFD mfd = MfdPanelInstaller.ResolveMfd();
                if (mfd == null) return;
                RetireStaleScreens();
                if (!MfdBezel.TryClaim(BezelRegistry.Wmc, preferLeft: true, mfd: mfd,
                        out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left))
                {
                    Fail("no free bezel button on either column");
                    return;
                }
                MFDScreen template = MfdBezel.FindTemplate(screens, true) ?? MfdBezel.FindTemplate(mfd, true);
                if (template == null)
                {
                    BezelRegistry.Release(BezelRegistry.Wmc);
                    return;
                }
                screen = Build(template, buttons[slot], out _);
                if (screen == null)
                {
                    Fail("the bezel button has no label or highlight");
                    return;
                }
                if (!MfdBezel.Bind(mfd, buttons, screens, slot, left, screen))
                {
                    Reset();
                    return;
                }
                bezelButton = buttons[slot];
                WingLog.Verbose("[WMC] installed on " + (left ? "left" : "right") + " bezel slot " + (slot + 1));
            }
            catch (Exception e)
            {
                Fail(e.Message);
                WingLog.Logger.LogError("[WMC] install failed: " + e);
            }
        }

        private static void RetireStaleScreens()
        {
            foreach (MFDScreen s in UnityEngine.Object.FindObjectsOfType<MFDScreen>())
                if (s != null && s.shortName == "WMC") UnityEngine.Object.Destroy(s.gameObject);
            BezelRegistry.Release(BezelRegistry.Wmc);
        }

        private void Fail(string reason)
        {
            Reset();
            gaveUp = true;
            WingLog.Logger.LogWarning("[WMC] could not install the panel (" + reason + "). The radial menu still gives the orders; the WMC hotkey says why it cannot open.");
        }

        private static readonly AvIcon[] TabIcons =
            { AvIcon.Target, AvIcon.AdjustmentsHorizontal, AvIcon.Coins };

        private MFDScreen Build(MFDScreen template, Button bezel, out float height)
        {
            TextMeshProUGUI label = bezel != null ? bezel.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            Image highlight = MfdPanelInstaller.FindHighlight(bezel);
            height = 0f;
            if (label == null || highlight == null) return null;

            RectTransform rootRect = MfdPanelInstaller.MakeRoot(template, "Wmc", false, true, out root, out height);

            var contentObject = new GameObject("Content", typeof(RectTransform));
            content = (RectTransform)contentObject.transform;
            content.SetParent(rootRect, false);
            AvLay.Fill(content);

            shell = AvConsole.Build(content, "WMC", "WING", WmcTabs.Labels.Length, AvTokens.PanelWidth, height);
            chips = shell.Chips(3);
            var items = new (AvIcon icon, string label)[WmcTabs.Labels.Length];
            for (int i = 0; i < items.Length; i++) items[i] = (TabIcons[i], WmcTabs.Labels[i]);
            shell.Tabs(items);
            WmcMotion.Attach(root);
            BuildFitButton();

            tactical = new WmcTactical();
            behaviour = new WmcBehaviour();
            supply = new WmcSupply();
            pages = new IWmcPage[] { tactical, behaviour, supply };
            hosts = new RectTransform[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] == null) continue;
                AvFlow page = shell.Page(i);
                hosts[i] = page.Content;
                pages[i].Build(page, shell.Ticker, i);
            }
            shell.PageChanged += OnPage;
            shell.Finish();

            MFDScreen s = root.AddComponent<MFDScreen>();
            s.shortName = "WMC";
            s.displayPanel = contentObject;
            s.aircraftOnly = false;
            s.label = label;
            s.highlight = highlight;
            AvDisplayGlass.Attach(content);
            return s;
        }

        private static readonly string[] FitLabels = { "FIT", "ALL", "FOLLOW" };
        private AvControl fitButton;
        private int fitStep = -1;
        private float fitAt;

        private void BuildFitButton()
        {
            fitButton = AvControl.Make(shell.Root, new AvControl.Spec("FIT", PressFit, AvButtonStyle.Quiet));
            AvLay.Place(fitButton.Rect, AvTokens.PanelWidth - AvGridTokens.Pad - 56f, 3f, 56f, AvGridTokens.Header - 6f);
            fitButton.gameObject.SetActive(WmcMap.Usable);
            SetFit(0);
        }

        private void PressFit()
        {
            fitAt = Time.unscaledTime;
            switch (fitStep)
            {
                case 0:
                    var box = new MapBox();
                    Aircraft player = context.Wing?.Player;
                    if (player != null) box.Add(player.GlobalPosition().x, player.GlobalPosition().z);
                    for (int i = 0; i < context.Count; i++)
                    {
                        Unit u = WmcContext.UnitOf(context.Rows[i].Id);
                        if (u == null) continue;
                        GlobalPosition g = u.GlobalPosition();
                        box.Add(g.x, g.z);
                    }
                    WmcMap.Fit(box);
                    SetFit(1);
                    break;
                case 1:
                    WmcMap.All();
                    SetFit(2);
                    break;
                default:
                    WmcMap.Follow();
                    SetFit(0);
                    break;
            }
        }

        private void SetFit(int step)
        {
            if (fitButton == null || step == fitStep) return;
            fitStep = step;
            fitButton.Label = FitLabels[step];
            fitButton.Help = step == 0 ? "Frame your aircraft and wing on the map."
                : step == 1 ? "Show the whole map." : "Follow your aircraft on the map.";
        }

        private void OnPage(int tab)
        {
            WmcNameField.BlurAny();
            AvPopup.CloseAny();
            tactical?.CloseWindows();
            nextRefresh = 0f;
        }

        public void FillContext() => Fill();

        private void Fill()
        {
            WingService wing = WingService.Instance;
            context.Wing = wing;

            context.Client = WingNet.ClientOnly;
            context.MissionTime = wing?.MissionTime ?? 0f;
            if (!context.Client)
            {
                context.Count = wing != null ? wing.FillSnapshot(context.Rows) : 0;
                context.Stale = false;
            }
            else
            {
                WingMirror mirror = WingNet.Mirror;
                context.Stale = mirror == null || mirror.Stale(Time.unscaledTime);
                context.Count = 0;
                if (mirror != null)
                    for (int i = 0; i < mirror.Count && i < context.Rows.Length; i++) context.Rows[context.Count++] = mirror[i];
            }

            context.Selection.Prune(context.Rows, context.Count);
            context.Rescope();
        }

        public void Refresh()
        {
            if (shell == null || pages == null) return;
            Fill();
            RefreshHeader();
            int page = shell.CurrentPage;
            IWmcPage p = page >= 0 && page < pages.Length ? pages[page] : null;
            if (p != null)
            {
                try
                {
                    if (page != shownPage) p.Shown(context);
                    p.Refresh(context);
                }
                catch (Exception e)
                {
                    if (pageFaults.Add(page)) WingLog.Logger.LogError("[WMC] the " + WmcTabs.Labels[page] + " page failed to refresh: " + e);
                }
            }
            bool emptyOrders = p is WmcTactical roster && roster.Sub == WmcTactical.SubOrders && context.Count == 0;
            string[] guide = context.Client || emptyOrders ? null : GuideFor(p);
            if (page != shownPage || !ReferenceEquals(guide, shownGuide)) { shell.Orders(page, guide); shownGuide = guide; }
            shownPage = page;
            bool fresh = WingToast.Last != null && Time.unscaledTime - WingToast.LastAt < 6f;
            WriteStatus(p?.Alert, context.Map.Prompt(context.ScopeLabel), fresh ? WingToast.Last : p?.Hint ?? "");
        }

        private string[] shownGuide;

        private static string[] GuideFor(IWmcPage p)
        {
            switch (p)
            {
                case WmcTactical t: return t.Sub == WmcTactical.SubFormation ? GuideWords.Formation : t.Sub == WmcTactical.SubRoute ? GuideWords.Route : GuideWords.Orders;
                case WmcBehaviour _: return GuideWords.Behaviour;
                case WmcSupply _: return GuideWords.Supply;
                default: return null;
            }
        }

        private void RefreshHeader()
        {
            if (fitStep > 0 && Time.unscaledTime - fitAt > 1f && WmcMap.Following) SetFit(0);
            int airborne = 0;
            for (int i = 0; i < context.Count; i++)
            {
                var duty = (MemberDuty)context.Rows[i].Duty;
                if (duty != MemberDuty.Grounded && duty != MemberDuty.Settled) airborne++;
            }
            int max = WingService.MaxMembers;
            int pending = !context.Client && SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0;

            if (Changed(0, context.Count * 100000 + max * 1000 + airborne * 100 + pending * 4 + (context.Client ? 2 : 0) + (context.Stale ? 1 : 0)))
            {
                shell.SetTitle(WmcHeader.Title(context.Count, max, airborne, pending, context.Client, context.Stale, out _));
            }
            WingVitals v = WingVitals.Of(context.Rows, context.Count);
            int fuelKey = v.Count * 100000 + Percent(v.MinFuel) * 100 + (v.BingoSlot + 1) * 10 + v.JokerSlot + 1;
            if (Changed(1, fuelKey)) Chip(0, WmcHeader.Fuel(v, out string s0), s0);
            int ammoKey = v.Count * 100000 + Percent(v.MinAmmo) * 100 + v.WinchesterSlot + 1;
            if (Changed(2, ammoKey)) Chip(1, WmcHeader.Ammo(v, out string s1), s1);
            int hostiles = context.Wing != null && !context.Client ? context.Wing.HostilesNear() : -1;
            shell.SetChipsShown(v.Count > 0 || hostiles > 0);
            if (Changed(3, (hostiles + 1) * 100 + v.DefendingSlot + 1)) Chip(2, WmcHeader.Threat(v, hostiles, out string s2), s2);
        }

        private static int Percent(float f) => float.IsNaN(f) ? -1 : Mathf.RoundToInt(f * 100f);

        private bool Changed(int slot, int key)
        {
            if (headerKeys[slot] == key) return false;
            headerKeys[slot] = key;
            return true;
        }

        private void Chip(int i, string text, string state)
        {
            if (chips != null && i < chips.Length) chips[i].Set(text, StateOf(state));
        }

        private static AvState StateOf(string state)
        {
            switch (state)
            {
                case "live": return AvState.Ready;
                case "warn": return AvState.Caution;
                case "danger": return AvState.Danger;
                case "info": return AvState.Info;
                default: return AvState.Inert;
            }
        }

        private string statusAlert, statusPrompt, statusAmbient;

        private void WriteStatus(string alert, string prompt, string ambient)
        {
            if (alert == statusAlert && prompt == statusPrompt && ambient == statusAmbient) return;
            statusAlert = alert; statusPrompt = prompt; statusAmbient = ambient;
            if (!string.IsNullOrEmpty(prompt)) shell.Footer.Set(prompt, AvState.Caution);
            else if (!string.IsNullOrEmpty(alert)) shell.Footer.Set(alert, AvState.Danger);
            else shell.Footer.Set(ambient, AvState.Inert);
        }
    }

    internal static class GuideWords
    {
        public static readonly string[] Orders =
        {
            "Select a flight-list row to address that aircraft. Shift-click adds another aircraft to the selection.",
        };

        public static readonly string[] Formation =
        {
            "The shape is the scope element's; stack moves the whole wing.",
        };

        public static readonly string[] Route =
        {
            "DRAW, then right-click the map to drop points; SEND TO WING flies them.",
        };

        public static readonly string[] Behaviour =
        {
            "Tap a profile to fly it; TUNE changes the scope's AI at once.",
        };

        public static readonly string[] Supply =
        {
            "Choose an airframe, crew, base and equipment. REQUISITION sends the aircraft shown above.",
        };
    }
}
