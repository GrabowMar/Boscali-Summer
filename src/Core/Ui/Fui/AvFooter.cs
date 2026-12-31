using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvAmbient
{
    public const int Lines = 3;
    public static Func<int, string> Status;

    internal static string Line(int index)
    {
        if (Status == null) return "";
        try { return Status(index) ?? ""; }
        catch (Exception ex) { AvStyleHost.WarnOnce("AvAmbient.Line", ex); Status = null; return ""; }
    }
}

/// <summary>
/// Draws the message strip at the bottom of a panel or window, with an info, caution or danger icon and an optional clock
/// and status line below the message.
/// </summary>
public sealed class AvFooter : AvPart
{
    private const float Pad = 12f, IconSize = 14f, StatusHeight = 17f;
    private readonly Image back, rule;
    private readonly TMP_Text text, icon;
    private readonly TMP_Text[] status = new TMP_Text[AvAmbient.Lines];
    private AvState state;
    private bool telemetryVisible;
    public float MinHeight { get; set; } = 30f;
    // The clock line under the message. A screen with several consoles shows it once at most.
    public bool Telemetry { get; set; } = true;
    // Once a message was shown its strip stays, so the page above does not jump when messages come and go.
    private float width = AvTokens.PanelWidth, height, kept;
    internal event Action SizeChanged;

    public AvFooter(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Footer");
        back = AvLay.Solid(Rect, "Back", Color.clear);
        AvLay.Fill(back.rectTransform);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.InfoCircle, IconSize, Color.white);
        text = AvText.Make(Rect, "Text", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft, true);
        AvText.Fit(text, true);
        text.overflowMode = TextOverflowModes.Ellipsis;
        for (int i = 0; i < status.Length; i++)
        {
            status[i] = AvText.Make(Rect, "Status" + i, AvTextRole.DataSmall, "",
                i == 0 ? TextAlignmentOptions.MidlineLeft : i == 1 ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineRight);
            AvText.Fit(status[i], false);
            status[i].enabled = false;
        }
        icon.enabled = false;
        back.enabled = rule.enabled = false;
        Restyle();
    }

    private bool ShowTelemetry(float w) => Telemetry && AvConsoleLook.Clock && w >= 300f &&
        !AvConsoleLook.DockedInRail && AvStyleHost.Theme != AvThemeId.Tactical && AvAmbient.Status != null;

    private static float MessageWidth(float w) => Mathf.Max(1f, w - 2f * Pad - IconSize - 7f);

    public void Set(string value, AvState next = AvState.Inert)
    {
        bool changed = AvText.Set(text, value);
        if (changed)
        {
            icon.enabled = !string.IsNullOrEmpty(value);
            back.enabled = rule.enabled = icon.enabled || telemetryVisible;
            PlaceStatus();
        }
        if (next != state) { state = next; Restyle(); }
        if (changed && SizeChanged != null && Mathf.Abs(Measure(width) - height) >= .5f) SizeChanged();
    }

    public override float Measure(float w)
    {
        bool hasText = !string.IsNullOrEmpty(text.text);
        bool telemetry = ShowTelemetry(w);
        if (!hasText && !telemetry && kept <= 0f) return 0f;
        float message = hasText ? AvText.Height(text, MessageWidth(w)) : 0f;
        float messageH = hasText ? Mathf.Clamp(message + 10f, MinHeight, AvGridTokens.Footer) : 0f;
        messageH = kept = Mathf.Max(kept, messageH);
        return messageH + (telemetry ? StatusHeight : 0f);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        width = slot.W;
        height = slot.H;
        if (height <= 0.5f)
        {
            if (telemetryVisible)
            {
                telemetryVisible = false;
                foreach (TMP_Text item in status) item.enabled = false;
            }
            back.enabled = rule.enabled = icon.enabled = false;
            return;
        }
        bool telemetry = ShowTelemetry(width) && height >= StatusHeight - 0.5f;
        bool hasText = !string.IsNullOrEmpty(text.text);
        if (telemetryVisible != telemetry)
        {
            telemetryVisible = telemetry;
            foreach (TMP_Text item in status) item.enabled = telemetry;
            if (telemetry) Tick();
        }
        icon.enabled = hasText;
        back.enabled = rule.enabled = hasText || telemetry;
        float messageHeight = Mathf.Max(0f, height - (telemetry ? StatusHeight : 0f));
        AvLay.Place(rule.rectTransform, 0f, 0f, width, 1f);
        AvLay.Place(icon.rectTransform, Pad, (messageHeight - IconSize) * .5f, IconSize, IconSize);
        AvLay.Place(text.rectTransform, Pad + IconSize + 7f, 0f, MessageWidth(width), messageHeight);
        PlaceStatus();
    }

    // A window's footer keeps its height: without a message the clock line stands in the middle, not under an empty strip.
    private void PlaceStatus()
    {
        if (!telemetryVisible) return;
        float top = (height - StatusHeight) * (string.IsNullOrEmpty(text.text) ? .5f : 1f), column = (width - 2f * Pad) / status.Length;
        for (int i = 0; i < status.Length; i++)
            AvLay.Place(status[i].rectTransform, Pad + i * column, top, column, StatusHeight);
    }

    public void Tick()
    {
        if (!telemetryVisible) return;
        for (int i = 0; i < status.Length; i++) AvText.Set(status[i], AvAmbient.Line(i));
    }

    public override void Restyle()
    {
        AvStyle style = AvStyleHost.FuiStyle("footer", state);
        back.color = AvStyleHost.Resolve(style.Background, AvTheme.SurfaceInert);
        rule.color = state == AvState.Caution || state == AvState.Danger ? AvInk.State(state) : AvInk.Hairline;
        text.color = AvStyleHost.Resolve(style.Color, AvInk.Dim);
        AvIcons.Set(icon, state == AvState.Danger ? AvIcon.AlertCircle :
            state == AvState.Caution ? AvIcon.AlertTriangle : AvIcon.InfoCircle, IconSize);
        icon.color = state == AvState.Inert ? AvInk.Select : AvInk.State(state);
        foreach (TMP_Text item in status) item.color = AvInk.Muted;
    }
}
