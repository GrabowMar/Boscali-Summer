using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Presentation;

internal sealed class MetOfficeInput
{
    private bool taken, ownsCursorFlag, mouseTouched, mouseWas, keyboardTouched, keyboardWas, pauseWas, releasePending;

    public bool MouseIsOurs => mouseTouched;

    public void Take()
    {
        taken = true;
        ownsCursorFlag = !CursorManager.GetFlag(CursorFlags.SelectionMenu);
        if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, true);
        pauseWas = GameplayUI.AllowPauseKeybind;
        GameplayUI.AllowPauseKeybind = false;
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return;
        if (!releasePending && Rewired.ReInput.controllers.Mouse != null)
        {
            mouseTouched = true;
            mouseWas = Rewired.ReInput.controllers.Mouse.enabled;
            Rewired.ReInput.controllers.Mouse.enabled = false;
        }
        releasePending = false;
        if (Rewired.ReInput.controllers.Keyboard != null)
        {
            keyboardTouched = true;
            keyboardWas = Rewired.ReInput.controllers.Keyboard.enabled;
            Rewired.ReInput.controllers.Keyboard.enabled = false;
        }
    }

    public void Give()
    {
        if (!taken) return;
        taken = false;
        if (ownsCursorFlag) CursorManager.SetFlag(CursorFlags.SelectionMenu, false);
        ownsCursorFlag = false;
        GameplayUI.AllowPauseKeybind = pauseWas;
        if (keyboardTouched && Rewired.ReInput.isReady && Rewired.ReInput.controllers?.Keyboard != null)
            Rewired.ReInput.controllers.Keyboard.enabled = keyboardWas;
        keyboardTouched = false;

        if (mouseTouched) releasePending = true;
        if (releasePending && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) Restore();
    }

    public void Tick()
    {
        if (releasePending && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) Restore();
    }

    public void Teardown()
    {
        if (releasePending) Restore();
    }

    private void Restore()
    {
        releasePending = false;
        if (mouseTouched && Rewired.ReInput.isReady && Rewired.ReInput.controllers?.Mouse != null)
            Rewired.ReInput.controllers.Mouse.enabled = mouseWas;
        mouseTouched = false;
    }
}

internal sealed class MetOfficeWindow : MonoBehaviour
{
    private const int SortOrder = 30004;
    private static readonly int ControlCount = Enum.GetValues(typeof(MetControl)).Length;

    private MetOfficeAdapter adapter;
    private readonly MetOfficeModel model = new MetOfficeModel();
    private readonly MetSkyPicker picker = new MetSkyPicker();
    private readonly MetOfficeInput input = new MetOfficeInput();
    private AvWindow window;
    private readonly AvControl[] control = new AvControl[ControlCount];
    private AvChip roleChip;
    private TMP_Text dtg;
    private Image backing;
    private readonly List<AvHit> hitList = new List<AvHit>(32);
    private readonly List<AvHelpTip> tipList = new List<AvHelpTip>(8);
    private AvHit hovered;
    private AvHelpTip tipHovered;
    private float nextRefresh, refusedUntil;

    private readonly AvControl[] classButtons = new AvControl[7];
    private MetSkyGallery gallery;
    private MetCard skyCard, stripCard;
    private MetSkyBody sky;
    private AvNote windNote;
    private MetFrontsBody fronts;
    private MetStripBody strip;

    internal bool IsOpen => window != null && window.Visible;

    internal static MetOfficeWindow Create(Transform parent, MetOfficeAdapter adapter)
    {
        var go = new GameObject("BoscaliMetOffice", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var view = go.AddComponent<MetOfficeWindow>();
        view.adapter = adapter;
        view.Build(go.transform);
        return view;
    }

    internal void Show()
    {
        bool wasOpen = IsOpen;
        window.Show();
        if (!wasOpen) input.Take();
        nextRefresh = 0f;
        Refresh();
    }

    internal void Close()
    {
        if (!IsOpen) return;
        window.Hide();
    }

    private void OnWindowClosed()
    {
        WindowPointer.Hover(ref hovered, null);
        if (tipHovered != null) { tipHovered.OnPointerExit(WindowPointer.Data()); tipHovered = null; }
        input.Give();
    }

    private void OnDestroy()
    {
        if (window != null && window.Visible) window.Hide();
        input.Teardown();
    }

    private void Update()
    {
        input.Tick();
        if (!IsOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
        Keys();

        if (input.MouseIsOurs)
        {
            Vector2 mouse = Input.mousePosition;
            AvHit under = null;
            for (int i = 0; i < hitList.Count; i++)
            {
                AvHit h = hitList[i];
                if (h != null && h.isActiveAndEnabled && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)h.transform, mouse, null)) { under = h; break; }
            }
            WindowPointer.Hover(ref hovered, under);
            SetTip(mouse);
            if (under != null && Input.GetMouseButtonDown(0)) ((IPointerClickHandler)under).OnPointerClick(WindowPointer.Data());
        }
        if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.25f; Refresh(); }
    }

    private void SetTip(Vector2 mouse)
    {
        AvHelpTip under = null;
        for (int i = 0; i < tipList.Count; i++)
        {
            AvHelpTip t = tipList[i];
            if (t != null && t.isActiveAndEnabled && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)t.transform, mouse, null)) { under = t; break; }
        }
        if (under == tipHovered) return;
        if (tipHovered != null) tipHovered.OnPointerExit(WindowPointer.Data());
        tipHovered = under;
        if (tipHovered != null) tipHovered.OnPointerEnter(WindowPointer.Data());
    }

    private void Keys()
    {
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
        if (Input.GetKeyDown(KeyCode.Backspace)) Press(MetControl.Auto);
        if (Input.GetKeyDown(KeyCode.R)) Press(MetControl.Reroll);
        if (Input.GetKeyDown(KeyCode.LeftArrow)) Press(MetControl.SkyPrev);
        if (Input.GetKeyDown(KeyCode.RightArrow)) Press(MetControl.SkyNext);
    }

    internal bool Press(MetControl id, int sky = -1)
    {
        if (adapter == null) return false;
        adapter.Fill(model);
        MetState state = MetOfficeRules.State(id, model);
        if (!state.Enabled)
        {
            window.Footer.SetHint(MetOfficeRules.Tip(id, model));
            refusedUntil = Time.unscaledTime + 2.5f;
            return false;
        }
        bool ok = id switch
        {
            MetControl.Pin => sky >= 0 && (sky == model.PinnedSky || adapter.PinSky(sky)),
            MetControl.SkyPrev => adapter.PinSky(picker.Step(model.PinnedSky, -1)),
            MetControl.SkyNext => adapter.PinSky(picker.Step(model.PinnedSky, 1)),
            MetControl.Auto => adapter.PinSky(-1),
            _ => adapter.Reroll(),
        };
        nextRefresh = 0f;
        return ok;
    }

    private AvControl.Spec Spec(MetControl id, string label, AvIcon icon = AvIcon.None) => new AvControl.Spec(label, () => Press(id), AvButtonStyle.Default, icon);
    private AvControl Reg(MetControl id, AvControl c) { control[(int)id] = c; return c; }

    private AvFlow Column(string name, float x, float width)
    {
        RectTransform col = AvLay.Child(window.Root, name);
        AvLay.Place(col, x - AvGridTokens.Pad, MetOfficeLayout.BodyTop - AvGridTokens.Pad, width + 2f * AvGridTokens.Pad, MetOfficeLayout.BodyHeight + 2f * AvGridTokens.Pad);
        return new AvFlow(col, window.Ticker, width + 2f * AvGridTokens.Pad, 0f);
    }

    private MetCard Card(AvFlow flow, string title) => flow.Add(new MetCard(flow.Content, window.Ticker, title));

    private void Build(Transform uiRoot)
    {
        window = AvWindow.Build(uiRoot, "MetOffice", "WEATHER CONSOLE", MetOfficeLayout.Width, MetOfficeLayout.Height, SortOrder);

        CanvasScaler scaler = window.Root.parent.GetComponent<CanvasScaler>();
        if (scaler != null && window.Root.parent.parent == uiRoot)
        {
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        }
        window.Closed += OnWindowClosed;
        window.CloseControl.Help = "Close the weather console (Esc or Ctrl+O).";
        window.Root.Find("Body").gameObject.SetActive(false);

        backing = AvLay.Solid(window.Root, "Backing", Color.clear);
        AvLay.Place(backing.rectTransform, 4f, MetOfficeLayout.Title + 2f, MetOfficeLayout.Width - 8f, MetOfficeLayout.Height - MetOfficeLayout.Footer - MetOfficeLayout.Title - 4f);
        backing.color = MetTitleTint.BackingColor();
        BuildTitleBar();
        BuildPicker();
        BuildRight();
        BuildStrip();
        window.Footer.Place(new AvSlot(0f, MetOfficeLayout.Height - MetOfficeLayout.Footer, MetOfficeLayout.Width, MetOfficeLayout.Footer));

        hitList.AddRange(window.Root.GetComponentsInChildren<AvHit>(true));
        tipList.AddRange(window.Root.GetComponentsInChildren<AvHelpTip>(true));

        for (int i = tipList.Count - 1; i >= 0; i--)
            if (tipList[i].GetComponent<AvHit>() != null) tipList.RemoveAt(i);
    }

    private void BuildTitleBar()
    {
        RectTransform r = window.Root;
        var title = r.Find("Title").GetComponent<TMP_Text>();
        AvLay.Place(title, 68f, 0f, 250f, 30f);
        float right = MetOfficeLayout.Width;
        AvFrame plate = AvFrame.Add(r, "IdPlate", AvChamfer.Diagonal(6f));
        AvLay.Place(plate.rectTransform, 8f, 5f, 52f, 20f);
        plate.Stroke = 0f;
        plate.Paint(EnvInk.Role("key"), Color.clear);
        TMP_Text plateText = AvText.Make(r, "IdPlateText", AvTextRole.DataStrong, "ENV", TextAlignmentOptions.Center);
        AvLay.Place(plateText, 8f, 5f, 52f, 20f);
        plateText.color = EnvInk.Role("ground");
        dtg = AvText.Make(r, "Dtg", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvLay.Place(dtg, right - 432f, 0f, 212f, 30f);
        dtg.color = EnvInk.Role("ink-muted");
        AvHelpTip.Attach(dtg.gameObject, MetCatalog.DtgHelp);
        roleChip = new AvChip(r);
        roleChip.Place(new AvSlot(right - 214f, 6f, 150f, 18f));
        window.Ticker.Register(roleChip);
        window.Ticker.Register(new MetTitleTint(plate, plateText, dtg, backing));
    }

    private void BuildPicker()
    {
        AvFlow f = Column("Picker", MetOfficeLayout.Pad, MetOfficeLayout.Left);
        var classSpecs = new AvControl.Spec[7];
        for (int i = 0; i < 7; i++) { var cls = (WeatherRegimeType)i; classSpecs[i] = new AvControl.Spec(MetCatalog.ClassWords[i], () => picker.Browse(cls)); }
        MetControlGrid classGrid = f.Add(new MetControlGrid(f.Content, classSpecs, 7, MetOfficeLayout.Row));
        for (int i = 0; i < 7; i++)
        {
            classButtons[i] = classGrid.Controls[i];
            classButtons[i].SingleLine();
            classButtons[i].Help = MetCatalog.ClassHelp;
        }
        gallery = f.Add(new MetSkyGallery(f.Content, s => Press(MetControl.Pin, s), Spec(MetControl.Auto, "AUTO\nMISSION WEATHER", AvIcon.Refresh)));
        Reg(MetControl.Auto, gallery.Auto);
    }

    private void BuildRight()
    {
        AvFlow f = Column("Sky", MetOfficeLayout.Width - MetOfficeLayout.Pad - MetOfficeLayout.Right, MetOfficeLayout.Right);
        skyCard = Card(f, "SKY OVERHEAD");
        Reg(MetControl.Reroll, skyCard.SetHeaderControl(Spec(MetControl.Reroll, "RE-ROLL", AvIcon.Refresh), 96f));
        sky = skyCard.Add(new MetSkyBody(skyCard.Content), MetOfficeLayout.SkyCard - MetOfficeLayout.CardChrome);
        MetCard around = Card(f, "WIND & FRONTS");
        windNote = around.Add(new AvNote(around.Content, AvTextRole.DataStrong, true), MetOfficeLayout.WindLine, 0f);
        fronts = around.Add(new MetFrontsBody(around.Content), MetOfficeLayout.FrontsBody);
    }

    private void BuildStrip()
    {
        stripCard = new MetCard(window.Root, window.Ticker, "ALONG THE WIND");
        window.Ticker.Register(stripCard);
        strip = stripCard.Add(new MetStripBody(stripCard.Content), MetOfficeLayout.StripBody);
        stripCard.Place(new AvSlot(MetOfficeLayout.Pad, MetOfficeLayout.TapeTop, MetOfficeLayout.Width - 2f * MetOfficeLayout.Pad, MetOfficeLayout.TapeCard));
    }

    private void Refresh()
    {
        if (adapter == null || window == null) return;
        adapter.Fill(model);
        picker.Sync(model);
        window.Footer.Set(MetOfficeRules.Status(model), model.Host && model.Captured ? AvState.Info : AvState.Caution);
        if (refusedUntil > 0f && Time.unscaledTime > refusedUntil && hovered == null && tipHovered == null) { window.Footer.SetHint(null); refusedUntil = 0f; }
        roleChip.Set(model.Host ? "HOST // ALL PLAYERS" : "READ ONLY", model.Host ? AvState.Ready : AvState.Caution);
        AvHelpTip.Attach(roleChip.Rect.gameObject, model.Host ? MetCatalog.RoleHostHelp : MetCatalog.RoleClientHelp);
        AvText.Set(dtg, MetOfficeText.Dtg(DateTime.UtcNow) + " · " + MetOfficeText.MissionClock(model.MissionSeconds));
        RefreshDesk();
        for (int i = 0; i < ControlCount; i++)
        {
            if (control[i] == null) continue;
            var id = (MetControl)i;
            control[i].Interactable = MetOfficeRules.State(id, model).Enabled;
            control[i].Help = MetOfficeRules.Tip(id, model);
        }
    }

    private void RefreshDesk()
    {
        for (int i = 0; i < classButtons.Length; i++) classButtons[i].Latched = (int)picker.Class == i;
        MetState pin = MetOfficeRules.State(MetControl.Pin, model);
        gallery.Show(picker.Class, model.PinnedSky, model.Captured ? model.SkyNumber - 1 : -1, pin.Enabled, MetOfficeRules.Tip(MetControl.Pin, model));
        control[(int)MetControl.Auto].Latched = model.Captured && model.PinnedSky < 0 && !model.Forced;
        sky.Set(model);
        skyCard.SetRail(sky.RailState);
        windNote.Set(model.Captured ? MetOfficeText.WindStrip(model.WindFromDeg, model.WindMps) : "");
        fronts.Set(model);
        strip.Set(model);
        stripCard.SetCaption(model.SkyRole.Length > 0 ? "OVERHEAD · " + model.SkyRole : "");
    }
}

internal sealed class MetTitleTint : AvPart
{
    private readonly AvFrame plate;
    private readonly TMP_Text plateText, dtg;
    private readonly Image backing;
    public MetTitleTint(AvFrame plate, TMP_Text plateText, TMP_Text dtg, Image backing) { this.plate = plate; this.plateText = plateText; this.dtg = dtg; this.backing = backing; }
    public static Color BackingColor() => EnvInk.Alpha(EnvInk.Role("ground"), 0.92f);
    public override void Place(AvSlot slot) { }
    public override void Restyle()
    {
        plate.Paint(EnvInk.Role("key"), Color.clear);
        plateText.color = EnvInk.Role("ground");
        dtg.color = EnvInk.Role("ink-muted");
        backing.color = BackingColor();
    }
}
