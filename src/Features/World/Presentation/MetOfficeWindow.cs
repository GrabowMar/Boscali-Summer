using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Presentation;

/// <summary>
/// The WEATHER CONSOLE window where the host pins a sky, re-rolls the clouds or returns to mission weather; other players
/// can open it but only read.
/// </summary>
internal sealed class MetOfficeWindow : MonoBehaviour
{
    private const int SortOrder = 30004;
    private static readonly int ControlCount = Enum.GetValues(typeof(MetControl)).Length;

    private MetOfficeAdapter adapter;
    private readonly MetOfficeModel model = new MetOfficeModel();
    private readonly MetSkyPicker picker = new MetSkyPicker();
    private readonly WindowInput input = new WindowInput();
    private AvWindow window;
    private readonly AvControl[] control = new AvControl[ControlCount];
    private AvChip roleChip;
    private TMP_Text dtg;
    private Image backing;
    private float nextRefresh, refusedUntil, commandedUntil;

    private readonly AvControl[] classButtons = new AvControl[7];
    private MetSkyGallery gallery;
    private AvCard skyCard, stripCard;
    private Image skyRail;
    private AvControl rerollControl, stormsControl;
    private TMP_Text stripCaption;
    private AvState skyRailState = AvState.Inert;
    private bool skyRailShown;
    private MetSkyBody sky;
    private MetWindBody wind;
    private MetStripBody strip;

    private int lastMissionSec = -1, lastControlStateKey;
    private long lastUtcMinute = -1;
    private bool controlStateKnown;
    private string lastSkyRole;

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
        if (!wasOpen)
        {
            MapControlRects.Register(window.Root);
            input.Take();
        }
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
        if (window != null && window.Root != null)
            MapControlRects.Unregister(window.Root);
        input.GiveBack();
    }

    private void OnDisable()
    {
        if (window != null && window.Root != null)
            MapControlRects.Unregister(window.Root);
        input.Force();
    }

    private void OnDestroy()
    {
        if (window != null && window.Visible) window.Hide();
        if (window != null && window.Root != null)
            MapControlRects.Unregister(window.Root);
        input.Force();
    }

    private void Update()
    {
        input.Tick();
        if (!IsOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
        Keys();
        input.Keep();
        input.Pointer(window.Root, Input.mousePosition, Input.GetMouseButtonDown(0));
        if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.25f; Refresh(); }
    }


    private void Keys()
    {
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
        if (Input.GetKeyDown(KeyCode.Backspace)) Press(MetControl.Auto);
        if (Input.GetKeyDown(KeyCode.R)) Press(MetControl.Reroll);
        if (Input.GetKeyDown(KeyCode.L)) Press(MetControl.LocalStorms);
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
            window.Footer.Set(MetOfficeRules.Tip(id, model), AvState.Caution);
            refusedUntil = Time.unscaledTime + 2.5f;
            return false;
        }
        bool ok = id switch
        {
            MetControl.Pin => sky >= 0 && (sky == model.PinnedSky || adapter.PinSky(sky)),
            MetControl.SkyPrev => adapter.PinSky(picker.Step(model.PinnedSky, -1)),
            MetControl.SkyNext => adapter.PinSky(picker.Step(model.PinnedSky, 1)),
            MetControl.Auto => adapter.PinSky(-1),
            MetControl.LocalStorms => adapter.ToggleLocalStorms(),
            _ => adapter.Reroll(),
        };
        nextRefresh = 0f;
        commandedUntil = Time.unscaledTime + 1f;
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

    private void Build(Transform uiRoot)
    {
        window = AvWindow.Build(uiRoot, "MetOffice", MfdStrings.Weather.WeatherConsole, MetOfficeLayout.Width, MetOfficeLayout.Height, SortOrder);
        window.Closed += OnWindowClosed;
        Transform defaultBody = window.Root.Find("Body");
        if (defaultBody != null) defaultBody.gameObject.SetActive(false);

        backing = AvLay.Solid(window.Root, "Backing", Color.clear);
        AvLay.Place(backing.rectTransform, 4f, MetOfficeLayout.Title + 2f, MetOfficeLayout.Width - 8f, MetOfficeLayout.Height - MetOfficeLayout.Footer - MetOfficeLayout.Title - 4f);
        backing.color = MetTitleTint.BackingColor();
        BuildTitleBar();
        BuildPicker();
        BuildRight();
        BuildStrip();
        window.Footer.Place(new AvSlot(0f, MetOfficeLayout.Height - MetOfficeLayout.Footer, MetOfficeLayout.Width, MetOfficeLayout.Footer));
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
        plate.Paint(AvInk.Key, Color.clear);
        TMP_Text plateText = AvText.Make(r, "IdPlateText", AvTextRole.DataStrong, MfdStrings.Weather.Env, TextAlignmentOptions.Center);
        AvLay.Place(plateText, 8f, 5f, 52f, 20f);
        plateText.color = AvInk.Ground;
        dtg = AvText.Make(r, "Dtg", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvLay.Place(dtg, right - 432f, 0f, 212f, 30f);
        dtg.color = AvInk.Muted;
        roleChip = new AvChip(r);
        roleChip.Place(new AvSlot(right - 214f, 6f, 150f, 18f));
        window.Ticker.Register(roleChip);
        window.Ticker.Register(new MetTitleTint(plate, plateText, dtg, backing));
    }

    private void BuildPicker()
    {
        AvFlow f = Column("Picker", MetOfficeLayout.Pad, MetOfficeLayout.Left);
        var classGrid = f.Add(new AvButtonGrid(f.Content, 7, MetOfficeLayout.Row, MetOfficeLayout.CellGap));
        for (int i = 0; i < 7; i++)
        {
            var cls = (WeatherRegimeType)i;
            AvControl btn = classGrid.Add(new AvControl.Spec(MetCatalog.ClassWords[i], () => picker.Browse(cls)));
            btn.SingleLine();
            classButtons[i] = btn;
        }
        gallery = f.Add(new MetSkyGallery(f.Content, s => Press(MetControl.Pin, s), Spec(MetControl.Auto, MfdStrings.Weather.AutoMissionWeather, AvIcon.Refresh)));
        Reg(MetControl.Auto, gallery.Auto);
    }

    private void BuildRight()
    {
        AvFlow f = Column("Sky", MetOfficeLayout.Width - MetOfficeLayout.Pad - MetOfficeLayout.Right, MetOfficeLayout.Right);
        skyCard = f.Add(new AvCard(f.Content, window.Ticker, MetOfficeLayout.Right, MfdStrings.Weather.SkyOverhead));
        skyRail = AvLay.Solid(skyCard.Rect, "HeroRail", Color.clear);
        skyRail.rectTransform.anchorMin = Vector2.zero;
        skyRail.rectTransform.anchorMax = new Vector2(0f, 1f);
        skyRail.rectTransform.pivot = new Vector2(0f, 0.5f);
        skyRail.rectTransform.sizeDelta = new Vector2(3f, 0f);
        skyRail.rectTransform.anchoredPosition = Vector2.zero;
        skyRail.gameObject.SetActive(false);
        rerollControl = Reg(MetControl.Reroll, AvControl.Make(skyCard.Rect, Spec(MetControl.Reroll, MfdStrings.Weather.ReRoll, AvIcon.Refresh)));
        AvLay.Place(rerollControl.Rect, MetOfficeLayout.Right - 10f - 96f, 2f, 96f, 18f);
        sky = skyCard.Flow.Add(new MetSkyBody(skyCard.Flow.Content));

        AvCard around = f.Add(new AvCard(f.Content, window.Ticker, MetOfficeLayout.Right, MfdStrings.Weather.WindFronts));
        stormsControl = Reg(MetControl.LocalStorms, AvControl.Make(around.Rect, Spec(MetControl.LocalStorms, MfdStrings.Weather.LocalStormsButton(true))));
        stormsControl.SingleLine();
        AvLay.Place(stormsControl.Rect, MetOfficeLayout.Right - 10f - 160f, 3f, 160f, 20f);
        wind = around.Flow.Add(new MetWindBody(around.Flow.Content));
        window.Ticker.Register(new AvRestyleHook(RestyleExtras));
        RestyleExtras();
    }

    private void BuildStrip()
    {
        float stripW = MetOfficeLayout.Width - 2f * MetOfficeLayout.Pad;
        stripCard = new AvCard(window.Root, window.Ticker, stripW, MfdStrings.Weather.AlongTheWind);
        window.Ticker.Register(stripCard);
        stripCaption = AvText.Make(stripCard.Rect, "Caption", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(stripCaption, false);
        AvLay.Place(stripCaption.rectTransform, 140f, 4f, stripW - 150f, 18f);
        strip = stripCard.Flow.Add(new MetStripBody(stripCard.Flow.Content));
        stripCard.Place(new AvSlot(MetOfficeLayout.Pad, MetOfficeLayout.TapeTop, stripW, MetOfficeLayout.TapeCard));
        stripCard.Flow.Relayout();
    }

    private void SetSkyRail(AvState state)
    {
        if (skyRailShown && skyRailState == state) return;
        skyRailShown = true;
        skyRailState = state;
        AvBind.Active(skyRail, true);
        RestyleExtras();
    }

    private void RestyleExtras()
    {
        if (skyRail != null && skyRailShown)
            AvBind.Color(skyRail, EnvDraw.StateColor(skyRailState));
        if (rerollControl != null) rerollControl.Restyle();
        if (stormsControl != null) stormsControl.Restyle();
        if (stripCaption != null) AvBind.Color(stripCaption, AvInk.Muted);
    }

    private void Refresh()
    {
        if (adapter == null || window == null) return;
        // Keep the last picture through the frame a command's field is rebuilt in, or every click flashes WAITING and greys the desk.
        if (adapter.Rebuilding && Time.unscaledTime < commandedUntil) { nextRefresh = 0f; return; }
        adapter.Fill(model);
        picker.Sync(model);
        if (Time.unscaledTime >= refusedUntil) window.Footer.Set(MetOfficeRules.Status(model), model.Host && model.Captured ? AvState.Info : AvState.Caution);
        roleChip.Set(model.Host ? MfdStrings.Weather.HostAllPlayers : MfdStrings.Weather.ReadOnly, model.Host ? AvState.Ready : AvState.Caution);
        DateTime utc = DateTime.UtcNow;
        long utcMinute = utc.Ticks / TimeSpan.TicksPerMinute;
        int missionSec = model.MissionSeconds < 0f || float.IsNaN(model.MissionSeconds) ? 0 : (int)model.MissionSeconds;
        if (utcMinute != lastUtcMinute || missionSec != lastMissionSec)
        {
            lastUtcMinute = utcMinute;
            lastMissionSec = missionSec;
            AvText.Set(dtg, MetOfficeText.Dtg(utc) + " · " + MetOfficeText.MissionClock(model.MissionSeconds));
        }
        RefreshDesk();
        int controlStateKey = (model.Host ? 1 : 0) | (model.Captured ? 2 : 0) | (model.PinnedSky < 0 && !model.Forced ? 4 : 0);
        if (!controlStateKnown || lastControlStateKey != controlStateKey)
        {
            controlStateKnown = true;
            lastControlStateKey = controlStateKey;
            for (int i = 0; i < ControlCount; i++)
            {
                if (control[i] == null) continue;
                var id = (MetControl)i;
                control[i].Interactable = MetOfficeRules.State(id, model).Enabled;
            }
        }
    }

    private void RefreshDesk()
    {
        for (int i = 0; i < classButtons.Length; i++) classButtons[i].Latched = (int)picker.Class == i;
        MetState pin = MetOfficeRules.State(MetControl.Pin, model);
        gallery.Show(picker.Class, model.PinnedSky, model.Captured ? model.SkyNumber - 1 : -1, pin.Enabled);
        control[(int)MetControl.Auto].Latched = model.Captured && model.PinnedSky < 0 && !model.Forced;
        sky.Set(model);
        SetSkyRail(sky.RailState);
        stormsControl.Latched = model.LocalStorms;
        stormsControl.Label = MfdStrings.Weather.LocalStormsButton(model.LocalStorms);
        wind.Set(model);
        strip.Set(model);
        if (!string.Equals(lastSkyRole, model.SkyRole, StringComparison.Ordinal))
        {
            lastSkyRole = model.SkyRole;
            AvText.Set(stripCaption, model.SkyRole.Length > 0 ? MfdStrings.Weather.Overhead(model.SkyRole) : "");
        }
    }
}

internal sealed class MetTitleTint : AvPart
{
    private readonly AvFrame plate;
    private readonly TMP_Text plateText, dtg;
    private readonly Image backing;
    public MetTitleTint(AvFrame plate, TMP_Text plateText, TMP_Text dtg, Image backing) { this.plate = plate; this.plateText = plateText; this.dtg = dtg; this.backing = backing; }
    public static Color BackingColor() => AvInk.Ground.WithAlpha(0.92f);
    public override void Place(AvSlot slot) { }
    public override void Restyle()
    {
        plate.Paint(AvInk.Key, Color.clear);
        plateText.color = AvInk.Ground;
        dtg.color = AvInk.Muted;
        backing.color = BackingColor();
    }
}
