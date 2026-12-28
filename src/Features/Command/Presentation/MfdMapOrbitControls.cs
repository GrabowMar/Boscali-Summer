using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The view buttons of the 3D relief map: compass to north, turn, tilt, TOP or 3D, fit, FOLLOW your aircraft and WASD
/// flight, with a readout of heading, tilt and zoom.
/// </summary>
internal static class MfdMapOrbitControls
{
    private const float Pad = 8f, Icon = 24f, H = 20f, Top = -3f, Gap = 2f, WasdW = 52f;
    private static RectTransform root;
    private static TMP_Text readout, needle;
    private static AvControl followButton, flyButton, perspButton;
    private static readonly AvControl[] navigation = new AvControl[6];
    private static float layoutWidth = -1f;
    private static int lastRevision = -1;
    private static bool lastFollowing, lastFlying, lastDrawing, lastTopDown, embedded;

    internal static bool Contains(Vector2 screenPoint) => root != null && root.gameObject.activeInHierarchy &&
        MapUiPointer.Contains(embedded ? MfdMapControls.Root : root, screenPoint);

    internal static void Tick(DynamicMap map)
    {
        if (map == null || map.mapBackground == null) return;
        bool drawing = MfdTerrainRelief.IsDrawing;
        if (!drawing && !MfdMapControls.Shown) return;
        RectTransform slot = MapSelectionDeck.ViewSlot;
        if (slot == null || !slot.gameObject.activeInHierarchy) return;
        if (root == null || root.parent != slot || embedded != MfdMapControls.Shown) Build(slot);
        if (!root.gameObject.activeInHierarchy) return;
        if (embedded && Mathf.Abs(layoutWidth - slot.rect.width) >= .5f) LayoutEmbedded(slot.rect.width);

        bool following = ReliefNavigator.Following, flying = ReliefNavigator.Flying, topDown = ReliefNavigator.IsTopDown;
        if (lastRevision == MfdTerrainRelief.ViewRevision && following == lastFollowing && flying == lastFlying &&
            drawing == lastDrawing && topDown == lastTopDown) return;
        lastRevision = MfdTerrainRelief.ViewRevision;
        lastFollowing = following;
        lastFlying = flying;
        lastDrawing = drawing;
        lastTopDown = topDown;
        for (int i = 0; i < navigation.Length; i++) navigation[i].Interactable = drawing;
        followButton.Interactable = flyButton.Interactable = perspButton.Interactable = drawing;
        int yaw = Mathf.RoundToInt(MfdTerrainRelief.Yaw);
        readout.text = !drawing ? MfdStrings.Map.Value3dReliefOff
            : Heading(yaw) + "°  " + MfdChromeLay.TwoDigits(Mathf.RoundToInt(MfdTerrainRelief.Pitch)) + "°  ×" +
              AvNum.Fixed(MfdTerrainRelief.Zoom, 1);

        if (needle != null) needle.rectTransform.localEulerAngles = new Vector3(0f, 0f, yaw);
        perspButton.Label = topDown ? MfdStrings.Map.Top : MfdStrings.Map.Value3d;
        perspButton.Latched = drawing && !topDown;
        followButton.Latched = following;
        flyButton.Latched = flying;
    }

    private static string Heading(int degrees)
    {
        string digits = AvNum.Fixed(Mathf.Abs(degrees), 0).PadLeft(3, '0');
        return degrees > 0 ? "+" + digits : degrees < 0 ? "-" + digits : digits;
    }

    private static void Build(RectTransform slot)
    {
        Restore();
        embedded = MfdMapControls.Shown;
        var go = new GameObject("NOAvionics.MapOrbit", typeof(RectTransform));
        root = go.GetComponent<RectTransform>();
        root.SetParent(slot, false);
        AvLay.Fill(root);
        float x = Pad, width = MapSelectionDeck.Width;
        AvControl compass = navigation[0] = Button("", AvIcon.ArrowUp, ReliefNavigator.North, ref x);
        needle = compass.Glyph;
        navigation[1] = Button("", AvIcon.ChevronLeft, () => ReliefNavigator.Turn(-15f), ref x);
        navigation[2] = Button("", AvIcon.ChevronRight, () => ReliefNavigator.Turn(15f), ref x);
        navigation[3] = Button(embedded ? MfdStrings.Map.TiltUp : "", AvIcon.ChevronUp, () => ReliefNavigator.Tilt(10f), ref x);
        navigation[4] = Button(embedded ? MfdStrings.Map.TiltDown : "", AvIcon.ChevronDown, () => ReliefNavigator.Tilt(-10f), ref x);
        perspButton = Button(MfdStrings.Map.Top, AvIcon.None, ReliefNavigator.TogglePerspective, ref x, 34f);
        navigation[5] = Button("", AvIcon.Maximize, ReliefNavigator.Fit, ref x);
        navigation[0].Rect.name = "Control NORTH";
        navigation[1].Rect.name = "Control TURN L";
        navigation[2].Rect.name = "Control TURN R";
        perspButton.Rect.name = "Control VIEW";
        navigation[5].Rect.name = "Control FIT";

        float right = width - Pad - WasdW;
        float end = right;
        flyButton = Button(MfdStrings.Map.Wasd, AvIcon.None, ReliefNavigator.ToggleFly, ref end, WasdW);
        end = right - Gap - Icon;
        followButton = Button(embedded ? MfdStrings.Map.Follow : "", AvIcon.CurrentLocation, ReliefNavigator.ToggleFollow, ref end);

        readout = AvText.Make(root, "Readout", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        MfdChromeLay.Place(readout.rectTransform, new Rect(x + 4f, Top, Mathf.Max(40f, right - Gap - Icon - 6f - x - 4f), H));
        readout.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        readout.raycastTarget = false;
        AvText.Fit(readout, false);
        if (embedded) LayoutEmbedded(slot.rect.width);
        lastRevision = -1;
    }

    private static void LayoutEmbedded(float width)
    {
        layoutWidth = width;
        float readoutWidth = Mathf.Min(164f, width * .33f);
        float cell = Mathf.Max(1f, (width - readoutWidth - 16f) / 5f);
        MfdChromeLay.Place(readout.rectTransform, new Rect(0f, 0f, readoutWidth - 4f, MfdMapControls.RowHeight));
        readout.alignment = TextAlignmentOptions.MidlineLeft;

        MfdChromeLay.Place(navigation[0].Rect, new Rect(readoutWidth, 0f, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(navigation[1].Rect, new Rect(readoutWidth + cell + 4f, 0f, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(navigation[2].Rect, new Rect(readoutWidth + (cell + 4f) * 2f, 0f, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(perspButton.Rect, new Rect(readoutWidth + (cell + 4f) * 3f, 0f, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(navigation[5].Rect, new Rect(readoutWidth + (cell + 4f) * 4f, 0f, cell, MfdMapControls.RowHeight));
        cell = Mathf.Max(1f, (width - 12f) / 4f);
        float y = -MfdMapControls.RowPitch;
        MfdChromeLay.Place(navigation[3].Rect, new Rect(0f, y, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(navigation[4].Rect, new Rect(cell + 4f, y, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(followButton.Rect, new Rect((cell + 4f) * 2f, y, cell, MfdMapControls.RowHeight));
        MfdChromeLay.Place(flyButton.Rect, new Rect((cell + 4f) * 3f, y, cell, MfdMapControls.RowHeight));
    }

    private static AvControl Button(string label, AvIcon icon, System.Action onClick, ref float x, float width = Icon)
    {
        AvControl control = AvControl.Make(root, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, icon));
        MfdChromeLay.Place(control.Rect, new Rect(x, Top, width, H));
        control.SingleLine();
        control.Bracket = 0f;
        x += width + Gap;
        return control;
    }

    internal static void Restore()
    {
        readout = needle = null;
        followButton = flyButton = perspButton = null;
        for (int i = 0; i < navigation.Length; i++) navigation[i] = null;
        layoutWidth = -1f;
        lastRevision = -1;
        if (root != null) { root.gameObject.SetActive(false); Object.Destroy(root.gameObject); }
        root = null;
    }
}
