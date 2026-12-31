using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The aircraft screen in the look of the MFD, one pane of glass along the edges of the screen: a strip across the top,
// a rail that opens one page at a time, the weapon stations and the sortie bar along the bottom. Everything between
// them is the aircraft.
// The native menu stays alive and unseen behind it. Every choice goes through its own controls, so the game and other
// mods still decide about prices, stores, checks and network calls. When this screen is off, the native one is untouched.
internal sealed class HangarScreen
{
    internal const float Height = 1080f, Edge = 8f, Strip = 48f, Top = Strip, Bottom = Height;
    private const float RailWidth = 88f, KeyPitch = 72f, PanelLeft = RailWidth, PanelWidth = 520f, MinPanelWidth = 340f;

    private sealed class Page
    {
        public HangarPageEntry Entry;
        public RailKey Key;
        public IHangarPage View;
        public AvConsole Console;
        public float BuiltWidth;
        public bool Offered = true;
    }

    private sealed class RailKey : HangarCard
    {
        private readonly TMP_Text icon, label;
        private readonly Image mark;

        public RailKey(RectTransform parent, HangarPageEntry entry) : base(parent, entry.Label)
        {
            icon = AvIcons.Make(Rect, entry.Icon, 26f, Color.white);
            icon.raycastTarget = false;
            label = AvText.Make(Rect, "Label", AvTextRole.Label, entry.Label, TextAlignmentOptions.Center);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            mark = AvLay.Solid(Rect, "Mark", Color.clear);
            mark.raycastTarget = false;
            AvTip.Set(Rect, entry.Help);
            Restyle();
        }

        protected override bool Quiet => true;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(icon, 0f, 11f, slot.W, 28f);
            AvLay.Place(label, 4f, 42f, slot.W - 8f, 20f);
            AvLay.Place(mark.rectTransform, slot.W - 3f, 0f, 3f, slot.H);
        }

        protected override void Ink(Color ink, Color dim)
        {
            icon.color = Selected ? ink : dim;
            label.color = Selected ? ink : Color.Lerp(ink, dim, .2f);
            mark.color = Selected ? ink : Color.clear;
        }
    }

    // The page the player left open, for the next visit.
    private static string lastPage = "aircraft";

    private readonly HangarConsole model;
    private readonly AircraftSelectionMenu menu;
    private readonly RectTransform native, root;
    private readonly HangarStage stage;
    private readonly HangarHeader header;
    private readonly HangarStations stations;
    private readonly HangarSortie sortie;
    private readonly HangarFeed feed;
    private readonly HangarInspect inspect;
    private readonly RectTransform rail, panel;
    private readonly AvFrame railPlate;
    private readonly Image railDivider;
    private readonly AvControl back;
    private readonly AvTicker ticker;
    private readonly List<Page> pages = new();
    private readonly List<AvControl> controls = new();
    private readonly List<(CanvasGroup Group, Vector2 Home)> lifted = new();
    private readonly AvFocusScope focusScope;
    private float effectivePanelWidth = PanelWidth;
    private Page open;
    private CanvasGroup veil, panelFade;
    private bool veiled, veilBlocked;
    private float veilAlpha, unfoldAlpha = 1f;
    private Vector2 area, corner;

    internal RectTransform Root => root;
    internal bool Shown => root != null && root.gameObject.activeSelf;
    internal float Width { get; private set; }
    internal float ActivePanelWidth => effectivePanelWidth;
    internal HangarStations Stations => stations;
    internal HangarInspect Inspect => inspect;

    // The free part of the screen, between the page and the right reserve (keeps framing identical across deck layouts).
    internal float FreeLeft => open != null ? PanelLeft + effectivePanelWidth : RailWidth;
    internal float FreeRight => Width - Edge - HangarSortie.RightReserve;
    // The aircraft stands higher than the card, so on a narrow screen it has the space above the card as well.
    internal float StageRight => Mathf.Max(FreeRight, Mathf.Min(Width, FreeLeft + 1000f));

    public HangarScreen(HangarConsole model, AircraftSelectionMenu menu)
    {
        this.model = model;
        this.menu = menu;
        native = (RectTransform)menu.transform;
        root = AvLay.Child(native, "BS_Hangar");
        try
        {
            root.SetAsFirstSibling();
            root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            AvLay.Nest(root, true);
            root.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
            ticker = root.gameObject.AddComponent<AvTicker>();
            ticker.Register(new AvRestyleHook(Restyle));

            stage = HangarStage.Create(this, menu);
            header = new HangarHeader(this, model, menu, ticker);
            stations = new HangarStations(this, model, ticker);
            sortie = new HangarSortie(this, model, menu, ticker);
            feed = new HangarFeed(this, ticker);
            inspect = new HangarInspect(this, model, menu, stage, ticker);

            rail = AvLay.Child(root, "Rail");
            railPlate = Pane(rail, "Plate");
            AvLay.Fill(railPlate.rectTransform);
            foreach (HangarPageEntry entry in HangarPageRegistry.Pages)
            {
                var page = new Page { Entry = entry, Key = new RailKey(rail, entry) };
                page.Key.Clicked = () => Toggle(page);
                ticker.Register(page.Key);
                pages.Add(page);
            }
            railDivider = AvLay.Solid(rail, "BackDivider", Color.clear);
            railDivider.raycastTarget = false;
            back = Control(rail, new AvControl.Spec(MfdStrings.Hangar.Back, menu.ReturnToMap, AvButtonStyle.Quiet, AvIcon.ChevronLeft));
            back.Flat = true;
            AvTip.Set(back.Rect, MfdStrings.Hangar.BackTip);
            panel = AvLay.Child(root, "Panel");
            panelFade = panel.gameObject.AddComponent<CanvasGroup>();
            focusScope = new AvFocusScope
            {
                Root = root,
                Context = "hangar",
                OnPrevPage = () => StepPage(-1),
                OnNextPage = () => StepPage(1),
                OnPrevSubTab = () => stations.StepStation(-1),
                OnNextSubTab = () => stations.StepStation(1),
                OnPrimaryAction = () => sortie.PressFly(),
                OnCancel = HandleCancel,
                OnOrbit = (dx, dy, dt) => stage.OrbitByStick(dx, dy, dt),
            };
            Restyle();
            root.gameObject.SetActive(false);
        }
        catch
        {
            // Nothing half-made stays in the game's menu.
            Object.Destroy(root.gameObject);
            throw;
        }
    }

    private void Restyle()
    {
        PaintPane(railPlate);
        railDivider.color = AvInk.Hairline;
        foreach (AvControl control in controls) control.Restyle();
    }

    // The one shade behind the rail, the stations, the sortie bar and the message feed. It keeps the pointer off the aircraft.
    internal static AvFrame Pane(RectTransform parent, string name)
    {
        AvFrame pane = AvFrame.Add(parent, name, default);
        pane.Stroke = 0f;
        pane.Shade = .3f;
        pane.raycastTarget = true;
        return pane;
    }

    internal static void PaintPane(AvFrame pane) => pane.Paint(PaneColor, Color.clear);

    // A page is two sheets of glass, its console on its ground. Next to it a single sheet must be as dark as both.
    internal static Color PaneColor => Glass.WithAlpha(1f - (1f - Glass.a) * (1f - Glass.a));

    private static Color Glass => AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert).WithAlpha(Mathf.Clamp(AvConsoleLook.Opacity, .35f, .97f));

    // A button outside the pages. Nothing else would repaint it when the player changes the theme.
    internal AvControl Control(RectTransform parent, AvControl.Spec spec)
    {
        AvControl made = AvControl.Make(parent, spec);
        controls.Add(made);
        return made;
    }

    // On the map a console lets some of the world through. Over the busy apron that makes its lists hard to read.
    // The ground also keeps drags and the wheel from reaching the aircraft behind it.
    internal static void Ground(AvConsole console)
    {
        Image ground = AvLay.Solid(console.Root, "Ground", Color.clear);
        AvLay.Fill(ground.rectTransform);
        ground.transform.SetAsFirstSibling();
        ground.raycastTarget = true;
        void Paint() => ground.color = Glass;
        console.Ticker.Register(new AvRestyleHook(Paint));
        Paint();
    }

    // ---- showing and hiding ----

    internal void Show(bool on)
    {
        if (on == veiled) return;
        if (on)
        {
            Fit();
            Veil(true);
            root.gameObject.SetActive(true);
            AvFocusNav.PushScope(focusScope);
            if (open == null && lastPage != null)
            {
                Open(lastPage);
                if (open == null) Open("aircraft");
            }
            Refresh();
        }
        else
        {
            inspect.Close();
            AvFocusNav.PopScope(focusScope);
            CloseOpenPage();
            AvTip.Dismiss();
            AvInput.ReleaseKeyboardGuard();
            root.gameObject.SetActive(false);
            Veil(false);
        }
        stage.StepBack(on);
        PlaceNotice(on);
    }

    // The native menu keeps running and answering its own controls. It is only not drawn and not clickable.
    private void Veil(bool on)
    {
        veiled = on;
        if (on)
        {
            if (veil == null && !menu.TryGetComponent(out veil)) veil = menu.gameObject.AddComponent<CanvasGroup>();
            veilAlpha = veil.alpha;
            veilBlocked = veil.blocksRaycasts;
            veil.alpha = 0f;
            veil.blocksRaycasts = false;
            LiftDialogs();
            return;
        }
        foreach ((CanvasGroup group, Vector2 home) in lifted)
        {
            if (group == null) continue;
            group.ignoreParentGroups = false;
            ((RectTransform)group.transform).anchoredPosition = home;
        }
        lifted.Clear();
        if (veil == null) return;
        veil.alpha = veilAlpha;
        veil.blocksRaycasts = veilBlocked;
    }

    // The game's note about a granted or refused aircraft goes beside our card, not under it.
    private void PlaceNotice(bool ours)
    {
        ReserveReport report = SceneSingleton<ReserveReport>.i;
        if (report == null || menu.reserveNoticePosition == null) return;
        report.SetPosition(ours ? root.TransformPoint(new Vector3(FreeRight - 60f, -Top - 60f)) : menu.reserveNoticePosition.position);
    }

    // The game's own dialogs stay in use. They come later in the hierarchy, so they draw above this screen.
    private void LiftDialogs()
    {
        lifted.RemoveAll(dialog => dialog.Group == null);
        Lift(menu.contributePanel);
        Lift(menu.noHangarsPanel);
        if (menu.aircraftInventoryMenu != null) Lift(menu.aircraftInventoryMenu.reserveNotice);
        foreach (WeaponSelector station in model.Selector.weaponSelectors)
            if (station != null && station.cargoManagerUI != null) Lift(station.cargoManagerUI.gameObject);
    }

    private void Lift(GameObject dialog)
    {
        if (dialog == null) return;
        if (!dialog.TryGetComponent(out CanvasGroup group)) group = dialog.AddComponent<CanvasGroup>();
        if (group.ignoreParentGroups) return;
        group.ignoreParentGroups = true;
        lifted.Add((group, ((RectTransform)dialog.transform).anchoredPosition));
    }

    internal void Dispose()
    {
        inspect?.Close();
        AvFocusNav.PopScope(focusScope);
        CloseOpenPage();
        AvTip.Dismiss();
        AvInput.ReleaseKeyboardGuard();
        if (veiled) Veil(false);
        stage.Release();
        if (root != null) Object.Destroy(root.gameObject);
    }

    // ---- layout ----

    // One design for every resolution and shape: 1080 units high, as wide as the screen is.
    private bool Fit()
    {
        Canvas canvas = menu.GetComponentInParent<Canvas>(true);
        if (canvas == null) return false;
        var screen = (RectTransform)canvas.rootCanvas.transform;
        Vector2 low = native.InverseTransformPoint(screen.TransformPoint(screen.rect.min));
        Vector2 high = native.InverseTransformPoint(screen.TransformPoint(screen.rect.max));
        Vector2 size = high - low, from = new(low.x - native.rect.xMin, native.rect.yMax - high.y);
        if (size.x < 1f || size.y < 1f || size == area && from == corner) return false;
        area = size;
        corner = from;
        float scale = size.y / Height;
        Width = size.x / scale;
        effectivePanelWidth = Mathf.Clamp(Width - PanelLeft - HangarSortie.RightReserve - Edge * 3f, MinPanelWidth, PanelWidth);
        AvLay.Place(root, from.x, from.y, Width, Height);
        root.localScale = new Vector3(scale, scale, 1f);

        stage.Place(Width, Height);
        header.Place(Width);
        AvLay.Place(rail, 0f, Top, RailWidth, Bottom - Top);
        PlaceKeys();
        AvLay.Place(railDivider.rectTransform, 10f, Bottom - Top - 60f, RailWidth - 20f, 1f);
        AvLay.Place(back.Rect, 2f, Bottom - Top - 54f, RailWidth - 4f, 48f);
        AvLay.Place(panel, PanelLeft, Top, effectivePanelWidth, Bottom - Top);
        float deckLeft = PanelLeft + effectivePanelWidth;
        float deckRight = Width;
        sortie.Place(deckLeft, deckRight);
        stations.Place(deckLeft, deckRight, sortie.TopEdge);
        feed.Place(Width, Top, HangarSortie.RightReserve);
        if (open != null && Mathf.Abs(open.BuiltWidth - effectivePanelWidth) > 1f)
        {
            Page active = open;
            CloseOpenPage();
            Unfold(active);
        }
        return true;
    }

    private void PlaceKeys()
    {
        int row = 0;
        foreach (Page page in pages)
        {
            page.Key.SetShown(page.Offered);
            if (page.Offered) page.Key.Place(new AvSlot(4f, 4f + row++ * KeyPitch, RailWidth - 8f, KeyPitch - 4f));
        }
    }

    // Some pages are only for some aircraft. When the open one is not for this one, the weapons take its place.
    private void OfferPages()
    {
        foreach (Page page in pages) page.Offered = page.Entry.Offered == null || page.Entry.Offered();
        PlaceKeys();
        if (open != null && !open.Offered) Open("weapons");
    }

    // Once a frame while the screen shows.
    internal void Tick()
    {
        if (Fit()) stage.StepBack(true);
        if (inspect.Tick()) return;
        if (panelFade != null && unfoldAlpha < 1f)
        {
            unfoldAlpha = AvMotion.ReducedMotion ? 1f : Mathf.MoveTowards(unfoldAlpha, 1f, Time.unscaledDeltaTime / 0.045f);
            panelFade.alpha = unfoldAlpha;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) HandleEscape();
        else if (!IsTextInputFocused() && !IsNativeDialogOpen())
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.Z)) model.Act(model.Undo);
            else if (ctrl && Input.GetKeyDown(KeyCode.Y)) model.Act(model.Redo);
            else if (Input.GetKeyDown(KeyCode.LeftBracket)) stations.StepStation(-1);
            else if (Input.GetKeyDown(KeyCode.RightBracket)) stations.StepStation(1);
            AvFocusNav.Tick(focusScope);
        }
    }

    private void StepPage(int delta)
    {
        // On the keyboard the brackets step the station, not the page.
        if (pages.Count == 0 || Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.RightBracket)) return;
        int cur = open != null ? pages.IndexOf(open) : 0;
        if (cur < 0) cur = 0;
        int next = cur;
        do next = (next + delta + pages.Count) % pages.Count;
        while (!pages[next].Offered && next != cur);
        if (pages[next] != open) Toggle(pages[next]);
    }

    private void HandleCancel()
    {
        if (IsTextInputFocused() || IsNativeDialogOpen()) return;
        AvTip.Dismiss();
        if (header != null && header.ClosePopups()) return;
        if (feed != null && feed.Expanded) { feed.Collapse(); return; }
        if (open != null && open.View is HangarPage page && page.HandleEscape()) return;
        if (open != null) { Toggle(open); return; }
        menu.ReturnToMap();
    }

    private void HandleEscape()
    {
        if (MapTool.TypingUntilFrame >= Time.frameCount || IsTextInputFocused() || IsNativeDialogOpen()) return;
        AvTip.Dismiss();
        if (header != null && header.ClosePopups()) return;
        if (feed != null && feed.Expanded) { feed.Collapse(); return; }
        if (open != null && open.View is HangarPage page && page.HandleEscape()) return;
        if (open != null) Toggle(open);
    }

    private static bool IsTextInputFocused()
    {
        EventSystem es = EventSystem.current;
        if (es == null || es.currentSelectedGameObject == null) return false;
        return es.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    private bool IsNativeDialogOpen()
    {
        if (menu.contributePanel != null && menu.contributePanel.activeInHierarchy) return true;
        if (menu.noHangarsPanel != null && menu.noHangarsPanel.activeInHierarchy) return true;
        foreach (WeaponSelector ws in model.Selector.weaponSelectors)
            if (ws != null && ws.cargoManagerUI != null && ws.cargoManagerUI.gameObject.activeInHierarchy) return true;
        return false;
    }

    // ---- pages ----

    internal void Open(string id)
    {
        Page page = pages.Find(candidate => candidate.Entry.Id == id);
        if (page != null && page.Offered && page != open) Toggle(page);
    }

    internal bool IsOpen(string id) => open != null && open.Entry.Id == id;

    private void Toggle(Page page)
    {
        bool fold = page == open;
        CloseOpenPage();
        lastPage = fold ? null : page.Entry.Id;
        if (!fold) Unfold(page);
        stage.StepBack(true);
        // The strip marks the station the weapons page is on.
        stations.Refresh();
    }

    private void Unfold(Page page) =>
        Try(page, () =>
        {
            if (page.View != null && Mathf.Abs(page.BuiltWidth - effectivePanelWidth) > 1f)
            {
                if (page.Console != null && page.Console.Root != null && page.Console.Root.gameObject.activeSelf)
                    page.View.Close();
                if (page.Console != null && page.Console.Root != null) Object.Destroy(page.Console.Root.gameObject);
                page.Console = null;
                page.View = null;
            }
            if (page.View == null)
            {
                page.BuiltWidth = effectivePanelWidth;
                page.Console = AvConsole.Build(panel, "hangar-" + page.Entry.Id, page.Entry.Label, 1, effectivePanelWidth, Bottom - Top);
                page.Console.SetFlush(page.Entry.Icon);
                page.Console.SetTitle(page.Entry.Label);
                page.Console.Footer.Telemetry = false;
                Ground(page.Console);
                IHangarPage view = page.Entry.Create();
                view.Build(page.Console, menu);
                page.Console.Finish();
                page.View = view;
            }
            page.Console.Root.gameObject.SetActive(true);
            page.Key.Selected = true;
            open = page;
            if (panelFade != null)
            {
                unfoldAlpha = AvMotion.ReducedMotion ? 1f : 0.65f;
                panelFade.alpha = unfoldAlpha;
            }
            page.View.Refresh();
        });

    private void CloseOpenPage()
    {
        if (open == null) return;
        Page page = open;
        open = null;
        page.Key.Selected = false;
        if (page.Console.Root != null) page.Console.Root.gameObject.SetActive(false);
        Try(page, page.View.Close);
        AvPopup.CloseAny();
    }

    // A page that fails, from this mod or from another one, only takes itself off the screen.
    private void Try(Page page, Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Page." + page.Entry.Id, e);
            if (open == page) open = null;
            if (page.Console != null && page.Console.Root != null) page.Console.Root.gameObject.SetActive(false);
            page.Key.Selected = false;
            page.Key.Available = false;
            AvTip.Set(page.Key.Rect, MfdStrings.Hangar.PageFailedTip);
        }
    }

    // ---- news ----

    internal void NewAircraft()
    {
        stage.NewAircraft();
        OfferPages();
        inspect.NewAircraft();
        if (!veiled) return;
        LiftDialogs();
        PlaceNotice(true);
        Refresh();
    }

    internal void Refresh()
    {
        if (!Shown) return;
        header.Refresh();
        stations.Refresh();
        sortie.Refresh();
        inspect.Refresh();
        if (open != null) Try(open, open.View.Refresh);
    }

    // Where the game's message log goes: above the stations, beside the panel.
    internal Vector3 LogCorner => root.TransformPoint(new Vector3(PanelLeft + effectivePanelWidth + Edge, -(stations.TopEdge - 16f)));
}
