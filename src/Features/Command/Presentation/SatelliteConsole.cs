using System;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

// Compact bottom relief chart bar: mode tabs (Tactical / Logistics / OPS), live readout, 2D toggle,
// contextual TAKE CONTROL action, and camera navigation tools on unified 0px tactical glass.
internal static class SatelliteConsole
{
    private static readonly (AvIcon icon, string label)[] Modes =
    {
        (AvIcon.Map2, MfdStrings.Map.TacticalMap),
        (AvIcon.Truck, MfdStrings.Map.LogisticsMap),
        (AvIcon.CallDown, MfdStrings.Operations.OpsUpper),
    };

    private static readonly AvControl[] navigation = new AvControl[6];
    private static AvControl mode2dBtn, controlBtn;
    private static RectTransform root, body;
    private static AvFrame surface;
    private static AvTabBar tabs;
    private static SatelliteMapReadout readout;
    private static SatelliteMode? shown;
    private static bool picking;
    private static int styleGeneration = -1;
    private static float width, height, nextRead;
    private static bool lastControlAvail, lastControlRelease;
    private static UnitControlKind lastControlKind;
    private static PersistentID lastControlUnitId = PersistentID.None;
    private static string lastControlLabel = "";
    private static Unit controlTargetUnit;

    private const float Inset = 4f, Gap = 4f, Row = AvTabBar.TabHeight;
    private const float Stacked = 570f, ShortReadout = 854f;
    private const float Mode2dW = 38f;
    private const float ControlMaxW = 148f;

    private static float HeaderHeight(float w) => w < Stacked ? 2f * Row + Gap :
        w < ShortReadout ? Row + 22f : Row;

    internal static int ModeCount => Modes.Length;
    internal static string Title(SatelliteMode mode) => Modes[(int)mode].label;
    internal static AvIcon Icon(SatelliteMode mode) => Modes[(int)mode].icon;

    internal static float Height(float width, float pixelsPerUnit)
    {
        float s = Mathf.Clamp(1f / Mathf.Max(.1f, pixelsPerUnit), 1f, 1.6f);
        float w = width / s;
        return s * (2f * Inset + HeaderHeight(w));
    }

    internal static void Layout(Canvas canvas, Rect band)
    {
        if (canvas == null || band.height < 1f) { Hide(); return; }
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.pivot = new Vector2(0, 1);
        root.anchoredPosition = new Vector2(band.x, band.y);
        root.sizeDelta = band.size;
        float scale = MfdLayout.ChartTextScale(canvas);
        width = band.width / scale;
        height = band.height / scale;
        AvLay.Place(body, 0, 0, width, height);
        body.localScale = new Vector3(scale, scale, 1);
        shown = null;
        Sync();
    }

    private static void Build(RectTransform canvas)
    {
        Reset();
        root = AvLay.Child(canvas, "NOAvionics.SatelliteConsole");
        AvLay.Nest(root, true);
        surface = MfdChromeLay.SmokedGlass(root, "Surface", 0f);
        AvLay.Fill(surface.rectTransform);
        surface.raycastTarget = true;
        MapUiPointer.Register(root);
        body = AvLay.Child(root, "Chart controls");
        tabs = new AvTabBar(body, Modes, i =>
        {
            var mode = (SatelliteMode)i;
            SatelliteOverlay.SetMode(mode);
            if (mode == SatelliteMode.Ops) SatelliteOverlay.SetOpsMask(15);
            Sync();
        });
        tabs.SetTip(0, MfdStrings.Chrome.SatTipTactical);
        tabs.SetTip(1, MfdStrings.Chrome.SatTipLogistics);
        tabs.SetTip(2, MfdStrings.Chrome.SatTipOps);
        readout = new SatelliteMapReadout(body);

        mode2dBtn = AvControl.Make(body, new AvControl.Spec(MfdStrings.Chrome.Chip2d, SwitchTo2d, AvButtonStyle.Quiet));
        mode2dBtn.SingleLine();
        mode2dBtn.SetLabelRole(AvTextRole.Micro);
        mode2dBtn.SetRadius(0f);
        mode2dBtn.Bracket = 0f;
        mode2dBtn.Flat = true;
        AvTip.Set(mode2dBtn.Rect, MfdStrings.Chrome.SwitchTo2dMap);

        controlBtn = AvControl.Make(body, new AvControl.Spec(MfdStrings.Chrome.TakeControlUpper, InvokeSelectedUnitControl, AvButtonStyle.Primary, AvIcon.Pilot));
        controlBtn.SingleLine();
        controlBtn.SetLabelRole(AvTextRole.Micro);
        controlBtn.SetRadius(0f);
        controlBtn.Bracket = 0f;
        controlBtn.SetGlyphSize(13f);
        controlBtn.gameObject.SetActive(false);
        AvTip.Set(controlBtn.Rect, MfdStrings.Chrome.TipTakeControl);

        navigation[0] = Button(body, "", AvIcon.ArrowUp, ReliefNavigator.North);
        navigation[1] = Button(body, "", AvIcon.Map2, ReliefNavigator.TogglePerspective);
        navigation[2] = Button(body, "", AvIcon.Maximize, ReliefNavigator.Fit);
        navigation[3] = Button(body, "", AvIcon.CurrentLocation, ReliefNavigator.ToggleFollow);
        navigation[4] = Button(body, "", AvIcon.Minus, () => ReliefMapHud.StepZoom(1f / 1.5f));
        navigation[5] = Button(body, "", AvIcon.Plus, () => ReliefMapHud.StepZoom(1.5f));
        string[] names =
        {
            MfdStrings.Map.NorthUp, MfdStrings.Map.TiltView, MfdStrings.Map.FitTheatre,
            MfdStrings.Map.FollowAircraft, MfdStrings.Map.ZoomOutLabel, MfdStrings.Map.ZoomInLabel
        };
        for (int i = 0; i < navigation.Length; i++)
        {
            navigation[i].Rect.name = names[i];
            AvTip.Set(navigation[i].Rect, names[i]);
            navigation[i].Flat = true;
            navigation[i].SetRadius(0f);
            navigation[i].Bracket = 0f;
            navigation[i].SetGlyphSize(16f);
        }
    }

    private static void SwitchTo2d()
    {
        CommandSettings s = CommandSettings.Current;
        if (s == null || s.MapRelief3D == null) return;
        s.MapRelief3D.Value = false;
        CommandOverlayState.NotifyAppearanceChanged();
    }

    private static void InvokeSelectedUnitControl()
    {
        if (lastControlRelease)
            MfdMapInteractions.InvokeUnitControl(controlTargetUnit, true, "sat-bar");
        else if (controlTargetUnit != null && !controlTargetUnit.disabled)
            MfdMapInteractions.InvokeUnitControl(controlTargetUnit, false, "sat-bar");
        nextRead = 0f;
        lastControlUnitId = PersistentID.None;
        Sync();
    }

    private static AvControl Button(RectTransform parent, string label, AvIcon icon, Action click)
    {
        var control = AvControl.Make(parent, new AvControl.Spec(label, click, AvButtonStyle.Quiet, icon));
        control.SingleLine();
        control.SetLabelRole(AvTextRole.Micro);
        control.SetRadius(0f);
        control.Bracket = 0f;
        control.SetGlyphSize(15f);
        return control;
    }

    private static void Arrange(SatelliteMode mode)
    {
        shown = mode;
        picking = MapPicker.IsBusy;
        nextRead = 0f;
        float usable = Mathf.Max(1f, width - Inset * 2f);
        float top = Inset;
        bool stacked = width < Stacked;
        float navW = Mathf.Min(width >= ShortReadout ? 204f : 176f, usable * .42f);
        float rightControlsW = navW + Gap + Mode2dW;
        float maxTabW = stacked ? usable : Mathf.Max(150f, usable - rightControlsW - Gap * 2f);
        float tabW = Mathf.Min(width >= ShortReadout ? 320f : 264f, maxTabW);
        tabs.Place(new AvSlot(Inset, top, tabW, Row));
        if (tabs.Selected != (int)mode) tabs.Select((int)mode, false);

        float navY = stacked ? top + Row + Gap : top;
        float modeX = width - Inset - navW - Gap - Mode2dW;
        AvLay.Place(mode2dBtn.Rect, modeX, navY, Mode2dW, Row);

        float navX = width - Inset - navW;
        float navSlot = (navW - 5f * Gap - Gap) / navigation.Length;
        for (int i = 0; i < navigation.Length; i++)
            AvLay.Place(navigation[i].Rect, navX + i * (navSlot + Gap) + (i >= 4 ? Gap : 0), navY, navSlot, Row);

        float ctrlW = 0f;
        if (lastControlAvail && controlBtn != null)
        {
            float availForCtrl = Mathf.Max(0f, modeX - (stacked ? Inset : Inset + tabW + 8f) - Gap);
            if (availForCtrl >= 76f)
            {
                ctrlW = Mathf.Clamp(Mathf.Ceil(controlBtn.PreferredWidth) + 10f, 76f, Mathf.Min(ControlMaxW, availForCtrl));
                AvLay.Place(controlBtn.Rect, modeX - Gap - ctrlW, navY, ctrlW, Row);
                AvBind.Active(controlBtn.Rect, true);
            }
            else
            {
                AvBind.Active(controlBtn.Rect, false);
            }
        }
        else if (controlBtn != null)
        {
            AvBind.Active(controlBtn.Rect, false);
        }

        bool secondLine = width < ShortReadout;
        float readX = secondLine ? Inset + 4f : Inset + tabW + 10f;
        float readEnd = secondLine && !stacked ? width - Inset : modeX - Gap - (ctrlW > 0f ? ctrlW + Gap : 0f);
        float readY = secondLine ? top + Row + (stacked ? Gap : 0f) : top;
        float readHeight = secondLine && !stacked ? 22f : Row;
        float readW = Mathf.Max(0f, readEnd - readX);
        AvBind.Active(readout.Text.rectTransform, readW >= 40f);
        if (readW >= 40f)
            AvLay.Place(readout.Text, readX, readY, readW, readHeight);
    }

    internal static void Sync()
    {
        if (root == null) return;
        AvBind.Active(root, true);
        var mode = SatelliteOverlay.Mode;
        if (styleGeneration != AvStyleHost.FuiGeneration)
        {
            styleGeneration = AvStyleHost.FuiGeneration;
            MfdChromeLay.PaintTacticalBar(surface, accentTop: true);
            readout.Text.color = AvInk.Ink;
            tabs.Restyle();
            if (mode2dBtn != null) mode2dBtn.Restyle();
            if (controlBtn != null) controlBtn.Restyle();
            foreach (var item in navigation) item.Restyle();
        }
        if (Time.unscaledTime < nextRead)
        {
            if (shown != mode || picking != MapPicker.IsBusy) Arrange(mode);
            return;
        }
        nextRead = Time.unscaledTime + .15f;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Unit singleUnit = null;
        if (map != null && map.selectedIcons != null && map.selectedIcons.Count == 1 &&
            map.selectedIcons[0] is UnitMapIcon singleIcon &&
            singleIcon.unit != null && !singleIcon.unit.disabled)
        {
            singleUnit = singleIcon.unit;
        }

        UnitControlAction controlAction = default;
        bool controlAvail = singleUnit != null &&
            UnitControlState.TryGetMapAction(singleUnit, out controlAction) &&
            controlAction.Available;
        PersistentID controlUnitId = controlAvail ? singleUnit.persistentID : PersistentID.None;
        bool controlRelease = controlAvail && controlAction.IsRelease;
        UnitControlKind controlKind = controlAvail ? controlAction.Kind : UnitControlKind.None;
        string controlLabel = controlAvail
            ? (string.IsNullOrEmpty(controlAction.Label)
                ? (controlRelease ? MfdStrings.Chrome.ReleaseUpper : MfdStrings.Chrome.TakeControlUpper)
                : controlAction.Label.ToUpperInvariant())
            : "";

        bool controlChanged = controlAvail != lastControlAvail || controlRelease != lastControlRelease ||
            controlKind != lastControlKind || controlUnitId != lastControlUnitId ||
            !string.Equals(controlLabel, lastControlLabel, StringComparison.Ordinal);

        if (controlChanged)
        {
            lastControlAvail = controlAvail;
            lastControlRelease = controlRelease;
            lastControlKind = controlKind;
            lastControlUnitId = controlUnitId;
            lastControlLabel = controlLabel;
            controlTargetUnit = controlAvail ? singleUnit : null;
            if (controlAvail && controlBtn != null)
            {
                controlBtn.Label = controlLabel;
                controlBtn.SetIcon(MfdMapInteractions.IconForControl(controlAction));
                controlBtn.SetStyle(controlRelease ? AvButtonStyle.Danger : AvButtonStyle.Primary);
            }
        }

        if (controlChanged || shown != mode || picking != MapPicker.IsBusy) Arrange(mode);

        navigation[0].Glyph.rectTransform.localEulerAngles = new Vector3(0, 0, MfdTerrainRelief.Yaw);
        navigation[1].Latched = !ReliefNavigator.IsTopDown;
        navigation[3].Latched = ReliefNavigator.Following;
        readout.Sync(map, mode);
    }

    internal static void ObserverChanged()
    {
        nextRead = 0f;
        if (readout == null) return;
        readout.ResetObserver();
        if (root != null && root.gameObject.activeInHierarchy) Sync();
    }

    internal static void Hide() => AvBind.Active(root, false);

    internal static void Reset()
    {
        if (root != null) { MapUiPointer.Unregister(root); root.gameObject.SetActive(false); UnityEngine.Object.Destroy(root.gameObject); }
        root = null; body = null; surface = null; tabs = null; readout = null;
        mode2dBtn = controlBtn = null;
        controlTargetUnit = null;
        lastControlAvail = lastControlRelease = false;
        lastControlKind = UnitControlKind.None;
        lastControlUnitId = PersistentID.None;
        lastControlLabel = "";
        Array.Clear(navigation, 0, navigation.Length);
        shown = null; picking = false; styleGeneration = -1; nextRead = 0f;
    }
}
