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

// The aircraft screen in the look of the MFD: a strip across the top, a rail that opens one page at a time, the weapon
// stations along the bottom and the sortie card in the corner. Everything between them is the aircraft.
// The native menu stays alive and unseen behind it. Every choice goes through its own controls, so the game and other
// mods still decide about prices, stores, checks and network calls. When this screen is off, the native one is untouched.
internal sealed class HangarScreen
{
    internal const float Height = 1080f, Edge = 8f, Strip = 48f, Top = Strip + Edge, Bottom = Height - Edge;
    private const float RailWidth = 84f, KeyPitch = 66f, PanelLeft = Edge + RailWidth + Edge, PanelWidth = 508f, MinPanelWidth = 340f;

    private sealed class Page
    {
        public HangarPageEntry Entry;
        public RailKey Key;
        public IHangarPage View;
        public AvConsole Console;
        public float BuiltWidth;
    }

    private sealed class RailKey : HangarCard
    {
        private readonly TMP_Text icon, label;

        public RailKey(RectTransform parent, HangarPageEntry entry) : base(parent, entry.Label)
        {
            icon = AvIcons.Make(Rect, entry.Icon, 21f, Color.white);
            icon.raycastTarget = false;
            label = AvText.Make(Rect, "Label", AvTextRole.Label, entry.Label, TextAlignmentOptions.Center);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            AvTip.Set(Rect, entry.Help);
            Restyle();
        }

        protected override bool Quiet => true;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(icon, 0f, 10f, slot.W, 24f);
            AvLay.Place(label, 4f, 38f, slot.W - 8f, 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            icon.color = Selected ? AvInk.Select : dim;
            label.color = Selected ? ink : dim;
            FontStyles style = Selected ? FontStyles.Bold : FontStyles.Normal;
            if (label.fontStyle != style) label.fontStyle = style;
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
    private readonly RectTransform rail, panel;
    private readonly AvFrame railPlate;
    private readonly Image railDivider, railEdge;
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

    // The free part of the screen, between the page and the right reserve (keeps framing identical across deck layouts).
    internal float FreeLeft => open != null ? PanelLeft + effectivePanelWidth : Edge + RailWidth;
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

            rail = AvLay.Child(root, "Rail");
            railPlate = AvFrame.Add(rail, "Plate", default);
            railPlate.Radius = 0f;
            railPlate.Stroke = 1f;
            railPlate.Shade = 0.045f;
            railPlate.Bracket = 0f;
            AvLay.Fill(railPlate.rectTransform);
            railPlate.raycastTarget = true;
            railEdge = AvLay.Solid(rail, "Edge", Color.clear);
            railEdge.raycastTarget = false;
            foreach (HangarPageEntry entry in HangarPageRegistry.Pages)
            {
                var page = new Page { Entry = entry, Key = new RailKey(rail, entry) };
                page.Key.Clicked = () => Toggle(page);
                ticker.Register(page.Key);
                pages.Add(page);
            }
            railDivider = AvLay.Solid(rail, "BackDivider", Color.clear);
            railDivider.raycastTarget = false;
            back = Control(rail, new AvControl.Spec(MfdStrings.Hangar.Back, menu.ReturnToMap, AvButtonStyle.Danger));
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
        float a = Mathf.Clamp(AvConsoleLook.Opacity, 0.35f, 0.98f);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.SurfaceSunken);
        Color inert = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        Color frame = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        railPlate.Paint(Color.Lerp(sunken, inert, 0.50f).WithAlpha(a), frame.WithAlpha(0.55f));
        railPlate.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
        railEdge.color = AvInk.Hairline.WithAlpha(.72f);
        railDivider.color = AvInk.Hairline.WithAlpha(.75f);
        foreach (AvControl control in controls) control.Restyle();
    }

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
        void Paint()
        {
            float a = Mathf.Clamp(AvConsoleLook.Opacity * 0.94f, 0.35f, 0.97f);
            Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.SurfaceSunken);
            ground.color = Color.Lerp(sunken, AvInk.Ground, 0.30f).WithAlpha(a);
        }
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
            if (open == null && lastPage != null) Open(lastPage);
            Refresh();
        }
        else
        {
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
        AvLay.Place(rail, Edge, Top, RailWidth, Bottom - Top);
        AvLay.Place(railEdge.rectTransform, RailWidth - 1f, 0f, 1f, Bottom - Top);
        for (int i = 0; i < pages.Count; i++)
            pages[i].Key.Place(new AvSlot(4f, 4f + i * KeyPitch, RailWidth - 8f, KeyPitch - 4f));
        AvLay.Place(railDivider.rectTransform, 10f, Bottom - Top - 63f, RailWidth - 20f, 1f);
        AvLay.Place(back.Rect, 4f, Bottom - Top - 52f, RailWidth - 8f, 48f);
        AvLay.Place(panel, PanelLeft, Top, effectivePanelWidth, Bottom - Top);
        float deckLeft = PanelLeft + effectivePanelWidth + Edge;
        float deckRight = Width - Edge;
        sortie.Place(deckLeft, deckRight);
        stations.Place(deckLeft, deckRight, sortie.TopEdge - Edge);
        feed.Place(FreeRight, Top, HangarSortie.RightReserve);
        if (open != null && Mathf.Abs(open.BuiltWidth - effectivePanelWidth) > 1f)
        {
            Page active = open;
            CloseOpenPage();
            Unfold(active);
        }
        return true;
    }

    // Once a frame while the screen shows.
    internal void Tick()
    {
        if (Fit()) stage.StepBack(true);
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
        if (pages.Count == 0) return;
        int cur = open != null ? pages.IndexOf(open) : 0;
        if (cur < 0) cur = 0;
        int next = (cur + delta + pages.Count * 4) % pages.Count;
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
        if (page != null && page != open) Toggle(page);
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
        if (open != null) Try(open, open.View.Refresh);
    }

    // Where the game's message log goes: above the stations, beside the panel.
    internal Vector3 LogCorner => root.TransformPoint(new Vector3(PanelLeft + effectivePanelWidth + Edge, -(stations.TopEdge - 16f)));
}
