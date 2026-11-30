using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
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
    internal sealed class WmcPanel : MfdPage, IWingService
    {
        public static WmcPanel Instance { get; private set; }
        public string Name => "WMC";

        private readonly WmcContext context = new WmcContext();
        private readonly WmcMapOverlay overlay = new WmcMapOverlay();
        private readonly int[] headerKeys = { -1, -1, -1, -1 };
        private IWmcPage[] pages;
        private WmcTactical tactical;
        private WmcForm form;
        private WmcRoute route;
        private WmcWingTable band;
        private float bandHeight = -1f;
        private WmcBehaviour behaviour;
        private WmcSupply supply;
        private int shownPage = -1;
        private readonly HashSet<int> pageFaults = new HashSet<int>();
        private bool wasVisible;
        private bool warned;

        public WmcPanel()
            : base("WMC", "WING", "Wmc", true, MfdMount.Wrap | MfdMount.Plate | MfdMount.NoClamp | MfdMount.PreferNative, TabItems())
        {
            Rail = new MfdRailInfo("WING", AvIcon.Formation, MfdRailGroup.Sortie, 0);
            Instance = this;
            context.Map.Placed += overlay.Ping;
        }

        internal void ReleaseInstance()
        {
            context.Map.ReleaseActive();
            if (Instance == this) Instance = null;
        }

        public override bool Visible => base.Visible && DynamicMap.mapMaximized;
        public override bool Enabled => WingManager.InPlayableState && WingSettings.Instance.ShowWmc.Value;
        protected override float RefreshInterval => WingFidelity.Interval(0.2f);

        public bool CommandShowing => Visible && Console != null && pages != null
            && Console.CurrentPage != WmcTabs.Route && Console.CurrentPage != WmcTabs.Supply;

        public bool OrdersShowing => Visible && Console != null && pages != null && Console.CurrentPage == WmcTabs.Orders;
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
                form?.CloseShapes();
                shownPage = -1;
            }
            wasVisible = visible;
            if (Failed && !warned)
            {
                warned = true;
                WingLog.Logger.LogWarning("[WMC] could not install the panel. The radial menu still gives the orders; the WMC hotkey says why it cannot open.");
            }
            if (Failed || !Enabled)
            {
                context.Map.Update(context, false);
                overlay.Hide();
                return;
            }
            if (Screen == null) return;

            context.Map.Update(context, visible);
            overlay.Tick(context, visible);
        }

        public override bool Open()
        {
            if (!Failed) return base.Open();
            WingToast.Show("The WMC could not install on the map's bezel (see the log); orders stay on the radial menu");
            return false;
        }

        public void Show(int tab)
        {
            if (Console == null || tab < 0 || tab >= WmcTabs.Labels.Length || pages[tab] == null) return;
            Console.SetPage(tab);
            RefreshSoon();
        }

        protected override void Clear()
        {
            WmcNameField.BlurAny();
            form?.CloseShapes(true);
            pages = null;
            tactical = null;
            form = null;
            route = null;
            band = null;
            bandHeight = -1f;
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
            warned = false;
        }

        private static readonly AvIcon[] TabIcons =
            { AvIcon.Flag, AvIcon.LayersSubtract, AvIcon.MapPin, AvIcon.AdjustmentsHorizontal, AvIcon.Coins };

        private static (AvIcon icon, string label)[] TabItems()
        {
            var items = new (AvIcon icon, string label)[WmcTabs.Labels.Length];
            for (int i = 0; i < items.Length; i++) items[i] = (TabIcons[i], WmcTabs.Labels[i]);
            return items;
        }

        protected override RectTransform Build(RectTransform host, float height)
        {
            base.Build(host, height);
            AvDisplayGlass.Attach(host);
            return null;
        }

        protected override void Compose(AvConsole console)
        {
            WmcMotion.Attach(Root);
            BuildFitButton();

            tactical = new WmcTactical();
            form = new WmcForm();
            route = new WmcRoute();
            behaviour = new WmcBehaviour();
            supply = new WmcSupply();
            band = tactical.BuildBand(console.Root);
            console.HeaderBand(band);
            band.Resized = SeatBand;
            pages = new IWmcPage[] { tactical, form, route, behaviour, supply };
            for (int i = 0; i < pages.Length; i++) pages[i].Build(console.Page(i), console.Ticker, i);
            console.PageChanged += OnPage;
        }

        // The strip grows and shrinks with the flight list; the console seats the tabs and the page under it.
        private void SeatBand()
        {
            if (Console == null || band == null) return;
            float h = band.Measure(AvTokens.PanelWidth - 2f * AvGridTokens.Pad);
            if (Mathf.Abs(h - bandHeight) < 0.5f) return;
            bandHeight = h;
            Console.Relayout();
        }

        private static readonly string[] FitLabels = { "FIT", "ALL", "FOLLOW" };
        private AvControl fitButton;
        private int fitStep = -1;
        private float fitAt;

        private void BuildFitButton()
        {
            fitButton = AvControl.Make(Console.Root, new AvControl.Spec("FIT", PressFit, AvButtonStyle.Quiet));
            AvLay.Place(fitButton.Rect, AvTokens.PanelWidth - AvGridTokens.Pad - 56f, 3f, 56f, AvGridTokens.Header - 6f);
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
            form?.CloseShapes();
            RefreshSoon();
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

        public override void Refresh()
        {
            if (Console == null || pages == null) return;
            Fill();
            int page = Console.CurrentPage;
            RefreshHeader();
            try
            {
                tactical.RefreshBand(context, page);
            }
            catch (Exception e)
            {
                if (pageFaults.Add(-1)) WingLog.Logger.LogError("[WMC] the flight strip failed to refresh: " + e);
            }
            SeatBand();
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
            bool emptyOrders = page == WmcTabs.Orders && context.Count == 0;
            string[] guide = context.Client || emptyOrders ? null : GuideFor(p);
            if (page != shownPage || !ReferenceEquals(guide, shownGuide)) { Console.Orders(page, guide); shownGuide = guide; }
            shownPage = page;
            bool fresh = WingToast.Last != null && Time.unscaledTime - WingToast.LastAt < 6f;
            WriteStatus(tactical.Alert, context.Map.Prompt(context.ScopeLabel), fresh ? WingToast.Last : p?.Hint ?? "");
        }

        private string[] shownGuide;

        private static string[] GuideFor(IWmcPage p)
        {
            switch (p)
            {
                case WmcTactical _: return GuideWords.Orders;
                case WmcForm _: return GuideWords.Formation;
                case WmcRoute _: return GuideWords.Route;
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
                Console.SetTitle(WmcHeader.Title(context.Count, max, airborne, pending, context.Client, context.Stale, out _));
            }
            int hostiles = context.Wing != null && !context.Client ? context.Wing.HostilesNear() : -1;
            band.SetVitals(WingVitals.Of(context.Rows, context.Count), hostiles);
        }

        private bool Changed(int slot, int key)
        {
            if (headerKeys[slot] == key) return false;
            headerKeys[slot] = key;
            return true;
        }

        private string statusAlert, statusPrompt, statusAmbient;

        private void WriteStatus(string alert, string prompt, string ambient)
        {
            if (alert == statusAlert && prompt == statusPrompt && ambient == statusAmbient) return;
            statusAlert = alert; statusPrompt = prompt; statusAmbient = ambient;
            if (!string.IsNullOrEmpty(prompt)) Console.Footer.Set(prompt, AvState.Caution);
            else if (!string.IsNullOrEmpty(alert)) Console.Footer.Set(alert, AvState.Danger);
            else Console.Footer.Set(ambient, AvState.Inert);
        }
    }

    internal static class GuideWords
    {
        public static readonly string[] Orders =
        {
            "Wing key + the letter on a button gives that order. Click a flight-list row to address one aircraft; shift-click adds another.",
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
