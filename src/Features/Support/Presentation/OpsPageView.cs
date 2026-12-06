using System.Collections.Generic;
using System.Text;
using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Features.Support.Domain.C2;

namespace BoscaliSummer.Features.Support.Presentation;

internal static class OpsInk
{
    public static Color Rail(AvState state) =>
        AvStyleHost.Resolve(AvStyleHost.FuiStyle("chip " + AvStates.Class(state)).Rail, AvTheme.RailInert);

    public static Color Word(AvState state) => state == AvState.Inert
        ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
        : AvStyleHost.FuiInk("chip " + AvStates.Class(state), AvTheme.TextPrimary);
}

internal static class OpsText
{
    public static TMP_Text Line(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align)
    {
        TMP_Text t = AvText.Make(parent, name, role, "", align, false);
        AvText.Fit(t, false);
        return t;
    }
}

internal static class OpsParts
{
    public static TMP_Text Wrapped(RectTransform p, string name, float x, float y, float w, float h, float size, bool strong = false) =>
        FrontKit.Wrap(p, name, x, y, w, h, size, TextAlignmentOptions.TopLeft, strong: strong);

    public static string[] BuildWords(string prefix, string suffix, int max)
    {
        var words = new string[max + 1];
        for (int i = 0; i < words.Length; i++) words[i] = prefix + i + suffix;
        return words;
    }

    public static Image[] Pips(RectTransform p, string name, int count)
    {
        var pips = new Image[count];
        for (int i = 0; i < count; i++) pips[i] = FrontKit.Solid(p, name + i, 0f, 0f, 1f, 1f, Color.clear);
        return pips;
    }

    public static void PlacePips(Image[] pips, float x, float y, float w, float h, float step)
    {
        for (int i = 0; i < pips.Length; i++) AvLay.Place(pips[i].rectTransform, x + i * step, y, w, h);
    }

    public static void Fill(Image[] pips, int filled, Color on, Color off)
    {
        for (int i = 0; i < pips.Length; i++)
        {
            Color c = i < filled ? on : off;
            if (pips[i].color != c) pips[i].color = c;
        }
    }
}

internal sealed class OpsTag
{
    private readonly AvFrame frame;
    private readonly TMP_Text text;

    public OpsTag(RectTransform parent, string name, float size, float tracking = 1f)
    {
        frame = FrontKit.Panel(parent, name + "Tag", 0f, 0f, 10f, 10f);
        text = FrontKit.Mono(parent, name + "Word", 0f, 0f, 10f, 10f, size, TextAlignmentOptions.Center, true, tracking);
    }

    public void Place(float x, float y, float w, float h, float inset = 0f)
    {
        AvLay.Place(frame.rectTransform, x, y, w, h);
        AvLay.Place(text.rectTransform, x + inset, y, w - inset, h);
    }

    public void Set(string word, Color ink, Color fill, Color edge)
    {
        FrontKit.Set(text, word, ink);
        frame.Paint(fill, edge);
    }

    public void Show(bool on)
    {
        if (frame.gameObject.activeSelf == on) return;
        frame.gameObject.SetActive(on);
        text.gameObject.SetActive(on);
    }

    public void Tone(string word, AvState state)
    {
        Color hue = AvInk.State(state);
        Set(word, FrontKit.Tone(state), hue.WithAlpha(0.14f), hue.WithAlpha(0.9f));
    }
}

internal sealed class FrontCardPart : AvPart
{
    private const float PadX = 12f;
    public const float Height = 98f;
    private static readonly string[] Rooms = { "ORBIT", "NETWORK", "SHADOW" };
    private static readonly string[] GradeWords = OpsParts.BuildWords("G", "", CallSheet.MaxGrade);
    private static readonly string[] QueueWords = OpsParts.BuildWords("", "/" + FrontRules.MaxQueue, FrontRules.MaxQueue);

    private readonly FrontSkin skin = new FrontSkin();
    private readonly AvFrame back;
    private readonly Image rail;
    private readonly TMP_Text icon, name, codename, stampIcon, blocker, readiness, supLabel, supWord, supValue;
    private readonly TMP_Text buildName, buildNote, queueLabel, queueCount, dirLabel, dirValue;
    private readonly OpsTag stamp, phase;
    private readonly Image supWell, supFill, supNeedle;
    private readonly Image[] pips, queuePips;
    private readonly FrontBar buildBar;
    private readonly AvControl open;
    private float width = 458f, barX, barW;
    private FrontCardView shown;
    private bool painted;
    private FrontStatus lastStatus = (FrontStatus)255;
    private readonly bool space;
    private string spaceStage = "—", spaceNext = "";

    public FrontCardPart(RectTransform parent, Front front, Action<Front> onOpen)
    {
        Rect = AvLay.Child(parent, "Front " + front);
        space = front == Front.Space;
        back = FrontKit.Panel(Rect, "Back", 0f, 0f, width, Height, 0f, 0f);
        rail = FrontKit.Solid(Rect, "Rail", 0f, 0f, 3f, Height, Color.clear);

        icon = AvIcons.Make(Rect, front == Front.Space ? AvIcon.Satellite : front == Front.Cyber ? AvIcon.Antenna : AvIcon.UsersGroup, 16f, AvInk.Ink);
        name = FrontKit.Cond(Rect, "Name", 34f, 5f, 124f, 26f, 13f, TextAlignmentOptions.MidlineLeft);
        name.characterSpacing = 2f;
        name.text = FrontRules.Name(front) + " · " + Rooms[(int)front];
        codename = FrontKit.Mono(Rect, "Codename", 160f, 5f, 66f, 26f, 10f, TextAlignmentOptions.MidlineLeft, false, 1.5f);
        codename.text = space ? "" : FrontWords.Callsign(front); // SPACE: the stage line replaces the codename (design §4)
        stamp = new OpsTag(Rect, "Stamp", 10f);
        stampIcon = AvIcons.Make(Rect, AvIcon.Clock, 14f, AvInk.Dim);
        open = AvControl.Make(Rect, new AvControl.Spec("OPEN", () => onOpen?.Invoke(front), AvButtonStyle.Primary));
        open.SingleLine();
        open.Help = front == Front.Space ? "Show the SPACE tab: satellites, launches, pads and hostile tracks, drawn on the map."
            : "Open the " + FrontRules.Name(front) + " front window: map, rail, programmes and perks.";

        pips = OpsParts.Pips(Rect, "Pip", CallSheet.MaxGrade - 1);
        readiness = FrontKit.Mono(Rect, "Readiness", 86f, 36f, 26f, 18f, 12f, TextAlignmentOptions.MidlineLeft, true);
        supLabel = FrontKit.Mono(Rect, "SupLabel", 114f, 36f, 70f, 18f, 10f, TextAlignmentOptions.MidlineLeft, false, 0.5f);
        supLabel.text = "SUPERIORITY";
        supWell = FrontKit.Solid(Rect, "SupWell", 0f, 0f, 0f, 12f, Color.clear);
        supFill = FrontKit.Solid(Rect, "SupFill", 0f, 0f, 0f, 10f, Color.clear);
        supNeedle = FrontKit.Solid(Rect, "SupNeedle", 0f, 0f, 3f, 16f, Color.clear);
        supWord = FrontKit.Mono(Rect, "SupWord", 0f, 36f, 84f, 18f, 11f, TextAlignmentOptions.MidlineLeft, true, 0.5f);
        supValue = FrontKit.Mono(Rect, "SupValue", 0f, 36f, 42f, 18f, 11f, TextAlignmentOptions.MidlineRight, true);

        dirLabel = FrontKit.Mono(Rect, "DirLabel", PadX, 58f, 72f, 16f, 10f, TextAlignmentOptions.MidlineLeft, false, 0.5f);
        dirLabel.text = space ? "STAGE" : "DIRECTIVE";
        dirValue = FrontKit.Mono(Rect, "DirValue", 86f, 58f, 200f, 16f, 11f, TextAlignmentOptions.MidlineLeft, true);
        queueLabel = FrontKit.Mono(Rect, "QueueLabel", 0f, 58f, 44f, 16f, 10f, TextAlignmentOptions.MidlineLeft, false, 0.5f);
        queueLabel.text = "QUEUE";
        queuePips = OpsParts.Pips(Rect, "QueuePip", FrontRules.MaxQueue);
        queueCount = FrontKit.Mono(Rect, "QueueCount", 0f, 58f, 34f, 16f, 11f, TextAlignmentOptions.MidlineRight, true);

        blocker = FrontKit.Mono(Rect, "Blocker", PadX, 78f, 434f, 16f, 11f, TextAlignmentOptions.MidlineLeft, true);
        phase = new OpsTag(Rect, "Phase", 10f);
        buildName = FrontKit.Mono(Rect, "BuildName", 80f, 78f, 150f, 16f, 11.5f, TextAlignmentOptions.MidlineLeft, true);
        buildBar = new FrontBar(Rect, skin, 236f, 81f, 100f, 10f);
        buildNote = FrontKit.Mono(Rect, "BuildNote", 0f, 78f, 104f, 16f, 10.5f, TextAlignmentOptions.MidlineRight);
        skin.Add(StyleStatic);
        LayoutFor(width);
    }

    public override float Measure(float w) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        if (Mathf.Abs(s.W - width) > 0.5f) LayoutFor(s.W);
    }

    /// <summary>SPACE card only: "S2 LAUNCH · PAD-1 1/3" on the stage line and "NEXT: …" when nothing blocks or builds.</summary>
    public void SpaceLine(string stage, string next)
    {
        if (!space || (stage == spaceStage && next == spaceNext)) return;
        spaceStage = stage ?? "—"; spaceNext = next ?? "";
        if (painted) Paint(shown);
    }

    private void LayoutFor(float w)
    {
        width = w;
        AvLay.Place(back.rectTransform, 0f, 0f, w, Height);
        AvLay.Place(rail.rectTransform, 0f, 0f, 3f, Height);
        AvLay.Place(icon.rectTransform, 12f, 9f, 18f, 18f);
        stamp.Place(228f, 7f, 124f, 22f, 22f);
        AvLay.Place(stampIcon.rectTransform, 234f, 11f, 14f, 14f);
        AvLay.Place(open.Rect, w - 82f, 5f, 72f, 26f);
        OpsParts.PlacePips(pips, 12f, 39f, 11f, 11f, 14f);
        barX = 186f; barW = Mathf.Max(80f, w - barX - 150f);
        AvLay.Place(supWell.rectTransform, barX, 39f, barW, 12f);
        AvLay.Place(supWord.rectTransform, barX + barW + 8f, 36f, 84f, 18f);
        AvLay.Place(supValue.rectTransform, w - 54f, 36f, 42f, 18f);
        AvLay.Place(dirValue.rectTransform, 86f, 58f, w - 270f, 16f);
        AvLay.Place(queueLabel.rectTransform, w - 134f, 58f, 44f, 16f);
        OpsParts.PlacePips(queuePips, w - 90f, 61f, 10f, 10f, 13f);
        AvLay.Place(queueCount.rectTransform, w - 44f, 58f, 34f, 16f);
        AvLay.Place(blocker.rectTransform, PadX, 78f, w - 2f * PadX, 16f);
        phase.Place(PadX, 78f, 62f, 16f);
        AvLay.Place(buildNote.rectTransform, w - 116f, 78f, 104f, 16f);
        if (painted) Paint(shown);
    }

    private void StyleStatic()
    {
        back.Paint(AvInk.Surface, AvInk.Hairline);
        supWell.color = AvInk.Ground.WithAlpha(0.92f);
        supNeedle.color = AvInk.Ink;
        Color dim = AvInk.Dim;
        supLabel.color = dim; codename.color = dim; icon.color = dim; queueLabel.color = dim; dirLabel.color = dim;
        name.color = AvInk.Ink;
    }

    public override void Restyle()
    {
        skin.Apply();
        if (painted) Paint(shown);
    }

    private static AvState StatusState(FrontStatus s) =>
        s == FrontStatus.Operational ? AvState.Ready : s == FrontStatus.Degraded ? AvState.Caution : s == FrontStatus.Offline ? AvState.Danger : AvState.Inert;

    private static string StatusWord(FrontStatus s) =>
        s == FrontStatus.Operational ? "OPERATIONAL" : s == FrontStatus.Degraded ? "DEGRADED" : s == FrontStatus.Offline ? "OFFLINE" : "WAITING";

    private static AvIcon StatusIcon(FrontStatus s) =>
        s == FrontStatus.Operational ? AvIcon.CircleCheck : s == FrontStatus.Degraded ? AvIcon.AlertTriangle : s == FrontStatus.Offline ? AvIcon.Unlink : AvIcon.Clock;

    public void Paint(in FrontCardView c)
    {
        shown = c;
        painted = true;
        AvState status = StatusState(c.Status);
        Color hue = AvInk.State(status);
        rail.color = c.Status == FrontStatus.Waiting ? AvInk.Frame : hue;
        if (lastStatus != c.Status) { lastStatus = c.Status; AvIcons.Set(stampIcon, StatusIcon(c.Status), 14f); }
        stampIcon.color = FrontKit.Tone(status);
        stamp.Tone(StatusWord(c.Status), status);

        FrontKit.Set(readiness, GradeWords[Mathf.Clamp(c.Grade, 0, CallSheet.MaxGrade)], AvInk.Ink);
        OpsParts.Fill(pips, c.Grade - 1, AvInk.Select, AvInk.Frame.WithAlpha(0.45f));
        Color tone = FrontKit.Tone(c.Tone);
        float half = barW * 0.5f, len = Mathf.Abs(c.Superiority) / 100f * half;
        supFill.color = AvInk.State(c.Tone).WithAlpha(c.Known ? 0.85f : 0f);
        AvLay.Place(supFill.rectTransform, barX + half + (c.Superiority >= 0 ? 0f : -len), 40f, len, 10f);
        AvLay.Place(supNeedle.rectTransform, barX + half + c.Superiority / 100f * half - 1.5f, 37f, 3f, 16f);
        supNeedle.gameObject.SetActive(c.Known);
        FrontKit.Set(supLabel, c.Known && !string.IsNullOrEmpty(c.Power) ? c.Power : "SUPERIORITY", AvInk.Ink);
        FrontKit.Set(supWord, c.Word, tone);
        FrontKit.Set(supValue, c.Known ? FrontKit.Signed(c.Superiority) : "—", tone);

        FrontKit.Set(dirValue, space ? spaceStage : c.Known ? c.Directive : "—", AvInk.Ink);
        FrontKit.Set(queueCount, c.Known ? QueueWords[Mathf.Clamp(c.QueueCount, 0, FrontRules.MaxQueue)] : "—", AvInk.Ink);
        OpsParts.Fill(queuePips, c.Known ? c.QueueCount : 0, AvInk.Select, AvInk.Frame.WithAlpha(0.45f));

        bool blocked = !string.IsNullOrEmpty(c.Alert);
        bool building = !blocked && c.Phase != ProgrammePhase.None;
        if (blocked || !space || building) FrontKit.Set(blocker, blocked ? c.Alert : "", c.AlertTone == AvState.Inert ? AvInk.Dim : FrontKit.Tone(c.AlertTone));
        else FrontKit.Set(blocker, spaceNext, AvInk.Dim);
        phase.Show(building);
        buildBar.Show(building);
        if (building)
        {
            phase.Tone(c.Phase == ProgrammePhase.Building ? "BUILDING" : "FUNDING", c.Phase == ProgrammePhase.Building ? AvState.Ready : AvState.Info);
            buildBar.Set(c.BuildProgress, c.Phase == ProgrammePhase.Building ? AvInk.State(AvState.Ready) : AvInk.Select);
        }
        FrontKit.Set(buildName, building ? c.Building : "", AvInk.Ink);
        FrontKit.Set(buildNote, building ? c.BuildNote ?? "" : "", AvInk.Dim);
    }
}

internal sealed class PerkRowPart : AvPart
{
    public const float Height = 21f;
    private const float StateX = 314f;
    private static readonly string[] RungWords = { "", "G1", "G2", "G3", "G4", "G5", "G6" };

    private readonly AvFrame back;
    private readonly Image rail;
    private readonly OpsTag badge;
    private readonly TMP_Text name, rung, price, state;
    private readonly Image[] pips;
    private PerkRowView shown;
    private bool has, hover;
    private float width = 458f;

    public PerkRowPart(RectTransform parent, Action<SupportActionId> inspect, SupportActionId id)
    {
        Rect = AvLay.Child(parent, "Perk " + id);
        back = FrontKit.Panel(Rect, "Back", 0f, 0f, width, Height);
        rail = FrontKit.Solid(Rect, "Rail", 0f, 0f, 3f, Height, Color.clear);
        badge = new OpsTag(Rect, "Code", 10f);
        badge.Place(10f, 1.5f, 36f, 18f);
        name = FrontKit.Mono(Rect, "Name", 52f, 0f, 134f, Height, 12f, TextAlignmentOptions.MidlineLeft, true);
        pips = OpsParts.Pips(Rect, "RungPip", CallSheet.MaxGrade - 1);
        OpsParts.PlacePips(pips, 190f, 5.5f, 7f, 10f, 9f);
        rung = FrontKit.Mono(Rect, "Rung", 238f, 0f, 22f, Height, 10f, TextAlignmentOptions.MidlineLeft);
        price = FrontKit.Mono(Rect, "Price", 262f, 0f, 48f, Height, 11f, TextAlignmentOptions.MidlineLeft, true);
        state = FrontKit.Mono(Rect, "State", StateX, 0f, 136f, Height, 10f, TextAlignmentOptions.MidlineLeft, true);
        AvHit hit = AvHit.On(back);
        hit.Hover = h => { hover = h; Look(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && has) inspect?.Invoke(shown.Id); };
        AvHelpTip.Attach(back.gameObject, "Arm this perk: the strip above shows its effect and price and offers FIRE. Nothing is spent until FIRE.");
        Layout(width);
        Restyle();
    }

    public override float Measure(float w) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        if (Mathf.Abs(s.W - width) > 0.5f) Layout(s.W);
    }

    private void Layout(float w)
    {
        width = w;
        AvLay.Place(back.rectTransform, 0f, 0f, w, Height);
        AvLay.Place(state.rectTransform, StateX, 0f, Mathf.Max(90f, w - StateX - 8f), Height);
    }

    public override void Restyle()
    {
        if (has) Paint(shown);
        else { Look(); rail.color = AvInk.Frame; rung.color = AvInk.Dim; }
    }

    private void Look()
    {
        bool sel = has && shown.Inspected;
        float stroke = sel ? 1.4f : 0.65f;
        if (back.Stroke != stroke) { back.Stroke = stroke; back.SetVerticesDirty(); }
        back.Paint(sel ? AvInk.Raised.WithAlpha(0.85f) : AvInk.Surface.WithAlpha(hover ? 0.8f : 0.55f), sel ? AvInk.Select : hover ? AvInk.Frame : AvInk.Hairline);

        badge.Set(has ? shown.Code : "", sel ? C2Kit.SlabInk : AvInk.Dim, sel ? AvInk.Select : AvInk.Ground.WithAlpha(0.6f), sel ? AvInk.Select : AvInk.Frame.WithAlpha(0.8f));
    }

    public void Paint(in PerkRowView r)
    {
        has = true; shown = r;
        bool live = r.Enabled || r.Armed;
        FrontKit.Set(name, r.Name, live ? AvInk.Ink : AvInk.Dim);
        FrontKit.Set(rung, RungWords[Mathf.Clamp(r.Rung, 0, RungWords.Length - 1)], AvInk.Dim);
        FrontKit.Set(price, r.Price, live ? AvInk.Ink : AvInk.Dim);
        FrontKit.Set(state, r.State, FrontKit.Tone(r.Tone));
        rail.color = AvInk.State(r.Tone == AvState.Inert ? AvState.Info : r.Tone).WithAlpha(r.Tone == AvState.Inert ? 0.5f : 1f);
        OpsParts.Fill(pips, Mathf.Max(0, r.Rung - 1), AvInk.Select, AvInk.Frame.WithAlpha(0.45f));
        Look();
    }
}

internal sealed class OrderStrip : AvPart
{
    public const float Height = 92f;
    private const float RightW = 100f;

    private readonly Image under;
    private readonly AvFrame back;
    private readonly Image rail;
    private readonly OpsTag badge, stamp;
    private readonly TMP_Text name, meta, price, brief, gate;
    private readonly AvControl primary, disarm;
    private readonly Action<bool, int> press;
    private StripView shown;
    private bool has, coded = true;
    private float width = 458f;

    public OrderStrip(RectTransform parent, Action<bool, int> press, Action disarmClick)
    {
        this.press = press;
        Rect = AvLay.Child(parent, "OrderStrip");
        under = FrontKit.Solid(Rect, "Under", 0f, 0f, width, Height, Color.clear);
        under.raycastTarget = true;
        back = FrontKit.Panel(Rect, "Back", 0f, 0f, width, Height, 6f, 7f);
        rail = FrontKit.Solid(Rect, "Rail", 0f, 0f, 3f, Height, Color.clear);
        badge = new OpsTag(Rect, "Code", 10f);
        name = FrontKit.Cond(Rect, "Name", 52f, 4f, 148f, 22f, 14f, TextAlignmentOptions.MidlineLeft);
        name.characterSpacing = 1.5f;
        stamp = new OpsTag(Rect, "Stamp", 10f);
        meta = FrontKit.Mono(Rect, "Meta", 286f, 4f, 70f, 22f, 10f, TextAlignmentOptions.MidlineLeft);
        price = FrontKit.Mono(Rect, "Price", 0f, 4f, 92f, 22f, 13f, TextAlignmentOptions.MidlineRight, true);
        brief = OpsParts.Wrapped(Rect, "Brief", 12f, 28f, 338f, 30f, 10.5f);
        gate = OpsParts.Wrapped(Rect, "Gate", 12f, 60f, 338f, 30f, 11f, true);
        primary = AvControl.Make(Rect, new AvControl.Spec("ARM", () => { if (has) this.press?.Invoke(shown.PrimaryFire, shown.Id); }, AvButtonStyle.Primary));
        primary.SingleLine();
        primary.Help = "ARM prepares the shown perk or package (nothing is spent). Once armed, FIRE sends it to the host, which charges and answers.";
        disarm = AvControl.Make(Rect, new AvControl.Spec("DISARM", disarmClick, AvButtonStyle.Quiet));
        disarm.SingleLine();
        disarm.Help = "Disarm whatever is armed. Nothing is spent or claimed.";
        Dock(AvGridTokens.Pad, width, 0f);
        Restyle();
    }

    public void Dock(float x, float w, float top)
    {
        width = w;
        AvLay.Place(Rect, x, top, w, Height);
        AvLay.Place(under.rectTransform, 0f, 0f, w, Height);
        AvLay.Place(back.rectTransform, 0f, 0f, w, Height);
        AvLay.Place(rail.rectTransform, 0f, 0f, 3f, Height);
        badge.Place(10f, 6f, 36f, 18f);
        stamp.Place(204f, 6f, 78f, 18f);
        AvLay.Place(price.rectTransform, w - RightW, 4f, 92f, 22f);
        float zone = w - RightW - 20f;
        AvLay.Place(brief.rectTransform, 12f, 28f, zone, 30f);
        AvLay.Place(gate.rectTransform, 12f, 60f, zone, 30f);
        AvLay.Place(primary.Rect, w - RightW + 4f, 28f, RightW - 12f, 26f);
        AvLay.Place(disarm.Rect, w - RightW + 4f, 58f, RightW - 12f, 26f);
        PlaceName(true);
    }

    private void PlaceName(bool withBadge)
    {
        coded = withBadge;
        AvLay.Place(name.rectTransform, withBadge ? 52f : 12f, 4f, withBadge ? 148f : 190f, 22f);
    }

    public override void Restyle()
    {
        under.color = AvInk.Ground.WithAlpha(1f);
        back.Paint(AvInk.Surface.WithAlpha(0.92f), AvInk.Frame);
        back.BracketColor = AvInk.Frame.WithAlpha(0.8f);
        name.color = AvInk.Ink;
        if (has) Paint(shown);
    }

    public void Paint(in StripView s)
    {
        shown = s; has = true;
        bool withBadge = !string.IsNullOrEmpty(s.Code);
        if (withBadge != coded) PlaceName(withBadge);
        badge.Show(withBadge);
        stamp.Show(!string.IsNullOrEmpty(s.Stamp));
        rail.color = AvInk.State(s.StampTone == AvState.Inert ? AvState.Info : s.StampTone);
        badge.Set(s.Code ?? "", AvInk.Dim, AvInk.Ground.WithAlpha(0.6f), AvInk.Frame.WithAlpha(0.8f));
        stamp.Tone(s.Stamp ?? "", s.StampTone);
        FrontKit.Set(name, s.Name ?? "", AvInk.Ink);
        FrontKit.Set(meta, s.Meta ?? "", AvInk.Dim);
        FrontKit.Set(price, s.Price ?? "", AvInk.Ink);
        FrontKit.Set(brief, s.Brief ?? "", AvInk.Ink);
        FrontKit.Set(gate, s.Gate ?? "", FrontKit.Tone(s.GateTone == AvState.Inert ? AvState.Info : s.GateTone));
        OpsKit.Label(primary, s.Primary ?? "ARM");
        primary.SetStyle(s.PrimaryFire ? AvButtonStyle.Danger : s.PrimaryEnabled ? AvButtonStyle.Primary : AvButtonStyle.Quiet);
        primary.Armed = s.PrimaryFire;
        OpsKit.Enable(primary, s.PrimaryEnabled);
        OpsKit.Enable(disarm, s.DisarmEnabled);
    }
}

internal sealed class CruisePart : AvPart
{
    public const float Height = 78f;
    private static readonly string[] LegWords = BuildLegWords();

    private static string[] BuildLegWords()
    {
        var words = new string[StrikeBallistics.MaxLegs + 1];
        for (int i = 0; i < words.Length; i++) words[i] = i + "/" + StrikeBallistics.MaxLegs + " LEGS";
        return words;
    }

    private readonly AvFrame back;
    private readonly Image rail;
    private readonly TMP_Text icon, name, legs, route, hint;
    private readonly OpsTag tag;
    private readonly Image[] pips;
    private readonly AvControl add, clear;
    private float width = 458f;

    public CruisePart(RectTransform parent, Action addLeg, Action cancelPick, Action clearRoute)
    {
        Rect = AvLay.Child(parent, "Perk Cruise");
        back = FrontKit.Panel(Rect, "Back", 0f, 0f, width, Height, 6f, 7f);
        rail = FrontKit.Solid(Rect, "Rail", 0f, 0f, 3f, Height, Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.Bolt, 16f, AvInk.Dim);
        AvLay.Place(icon.rectTransform, 12f, 9f, 18f, 18f);
        name = FrontKit.Cond(Rect, "Name", 34f, 5f, 92f, 24f, 13f, TextAlignmentOptions.MidlineLeft);
        name.characterSpacing = 2f;
        name.text = "CRUISE SALVO";
        tag = new OpsTag(Rect, "Tag", 10f);
        tag.Place(130f, 8f, 92f, 20f);
        pips = OpsParts.Pips(Rect, "LegPip", StrikeBallistics.MaxLegs);
        OpsParts.PlacePips(pips, 286f, 12f, 9f, 12f, 12f);
        legs = FrontKit.Mono(Rect, "Legs", 366f, 5f, 80f, 24f, 11f, TextAlignmentOptions.MidlineRight, true);
        route = FrontKit.Mono(Rect, "Route", 12f, 31f, 434f, 16f, 11f, TextAlignmentOptions.MidlineLeft, true);
        hint = FrontKit.Mono(Rect, "Hint", 12f, 50f, 196f, 24f, 10.5f, TextAlignmentOptions.MidlineLeft, true);
        hint.enableWordWrapping = true;
        add = AvControl.Make(Rect, new AvControl.Spec("ADD LEG", null, AvButtonStyle.Primary));
        add.SingleLine();
        clear = AvControl.Make(Rect, new AvControl.Spec("CLEAR ROUTE", clearRoute, AvButtonStyle.Default));
        clear.SingleLine();
        add.Clicked += () => { if (steering) cancelPick?.Invoke(); else addLeg?.Invoke(); };
        add.Help = "ADD LEG: arm one map pick, then right-click the map for the next leg. While a pick is armed this reads CANCEL PICK: it drops the pick and keeps the confirmed route.";
        clear.Help = "CLEAR ROUTE: ask the host to drop every confirmed leg; the missiles fly direct again.";
        LayoutFor(width);
        Restyle();
    }

    private bool steering, painted;
    private AvState tone = AvState.Ready;

    public override float Measure(float w) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        if (Mathf.Abs(s.W - width) > 0.5f) LayoutFor(s.W);
    }

    private void LayoutFor(float w)
    {
        width = w;
        AvLay.Place(back.rectTransform, 0f, 0f, w, Height);
        AvLay.Place(legs.rectTransform, w - 92f, 5f, 80f, 24f);
        AvLay.Place(route.rectTransform, 12f, 31f, w - 24f, 16f);
        AvLay.Place(add.Rect, w - 242f, 50f, 112f, 24f);
        AvLay.Place(clear.Rect, w - 124f, 50f, 112f, 24f);
        OpsParts.PlacePips(pips, w - 92f - pips.Length * 12f - 8f, 12f, 9f, 12f, 12f);
    }

    public override void Restyle()
    {
        back.Paint(AvInk.Surface.WithAlpha(0.62f), AvInk.Hairline);
        back.BracketColor = AvInk.Frame.WithAlpha(0.8f);
        name.color = AvInk.Ink;
        icon.color = AvInk.Dim;
        if (painted) rail.color = AvInk.State(tone);
    }

    public void Paint(OpsPageView v)
    {
        painted = true;
        steering = v.Steering;
        tone = v.Steering ? AvState.Caution : AvState.Ready;
        rail.color = AvInk.State(tone);
        tag.Tone(v.Steering ? "PICKING" : "IN FLIGHT", tone);
        FrontKit.Set(legs, LegWords[Mathf.Clamp(v.CruiseLegs, 0, StrikeBallistics.MaxLegs)], AvInk.Ink);
        OpsParts.Fill(pips, v.CruiseLegs, AvInk.Select, AvInk.Frame.WithAlpha(0.45f));
        bool routed = v.CruiseRoute.Length > 0;
        FrontKit.Set(route, routed ? v.CruiseRoute : "FLYING DIRECT", routed ? FrontKit.Tone(AvState.Info) : AvInk.Dim);
        FrontKit.Set(hint, v.Steering ? "RIGHT-CLICK THE MAP FOR LEG " + (v.CruiseLegs + 1) : "", FrontKit.Tone(AvState.Caution));
        OpsKit.Label(add, v.Steering ? "CANCEL PICK" : "ADD LEG");
        add.SetStyle(v.Steering ? AvButtonStyle.Default : AvButtonStyle.Primary);
        OpsKit.Enable(add, v.Steering || v.CruiseLegs < StrikeBallistics.MaxLegs);
        OpsKit.Enable(clear, routed || v.CruiseLegs > 0);
    }
}

internal enum FrontStatus : byte { Waiting, Operational, Degraded, Offline }

internal enum ProgrammePhase : byte { None, Funding, Building }

internal struct FrontCardView
{
    public Front Front;
    public bool Known;
    public FrontStatus Status;
    public int Grade, Superiority;

    public string Word, Directive, Building, BuildNote, Alert;

    public string Power;
    public int QueueCount;
    public AvState Tone, AlertTone;
    public ProgrammePhase Phase;
    public float BuildProgress;
}

internal struct PerkRowView
{
    public SupportActionId Id;
    public Front Front;
    public int Rung;
    public string Code, Name, RungWord, Price, State;
    public AvState Tone;
    public bool Enabled, Armed, Pending, Inspected;
}

internal struct StripView
{
    public bool Has;
    public string Code, Stamp, Name, Meta, Price, Brief, Gate, Primary;
    public AvState StampTone, GateTone;
    public bool PrimaryEnabled, PrimaryFire, DisarmEnabled;

    public int Id;
}

internal sealed class OpsPageView
{
    public int Allocation, PerksReady, PerksTotal, FrontsAhead, Alerts;
    public readonly FrontCardView[] Cards = new FrontCardView[FrontRules.FrontCount];
    public readonly List<PerkRowView> Perks = new List<PerkRowView>(24);

    public readonly string[] PowerLine = { "", "", "" };
    public string Words = "";
    public AvState WordsTone = AvState.Ready;
    public bool Armed, Pending;
    public string FrontWords = "";
    public StripView PerkStrip;
    public bool CruiseFlying, Steering;
    public string CruiseRoute = "";
    public int CruiseLegs;
    public AvState FrontWordsTone = AvState.Inert;
}

internal static class OpsPageViews
{
    private const string Dot = " · ";

    public static AvState SuperiorityTone(int superiority) =>
        superiority >= 20 ? AvState.Ready : superiority > -20 ? AvState.Info : superiority > -60 ? AvState.Caution : AvState.Danger;

    public static void Cards(OpsPageView v, FrontStateData d, bool known, float now, bool online = true, int[] grades = null)
    {
        int ahead = 0, alerts = 0;
        for (int i = 0; i < FrontRules.FrontCount; i++)
        {
            var f = (Front)i;
            FrontCardView c = default;
            c.Front = f; c.Known = known;
            c.Grade = grades != null && i < grades.Length ? Math.Max(1, grades[i]) : 1;
            FrontRow row = known && d != null ? d.Fronts[i] : null;
            if (row == null)
            {
                c.Status = FrontStatus.Waiting; c.Word = "NO LINK"; c.Tone = AvState.Inert; c.Directive = "—"; c.Power = ""; v.PowerLine[i] = "";
                c.Building = ""; c.BuildNote = "";
                c.Alert = "WAITING FOR HOST" + Dot + "FRONT STATE NOT RECEIVED"; c.AlertTone = AvState.Inert;
                v.Cards[i] = c;
                continue;
            }
            c.Superiority = row.Superiority;
            c.QueueCount = row.Queue.Count;
            c.Word = FrontSuperiority.Word(row.Superiority);
            c.Power = FrontSuperiority.PowerWord(row.Superiority);
            v.PowerLine[i] = FrontSuperiority.PowerLine(row.Superiority);
            c.Tone = SuperiorityTone(row.Superiority);
            c.Directive = FrontRules.Name(row.Directive);
            if (row.Superiority >= 20) ahead++;

            int conditions = 0;
            string blocker = null;
            AvState bt = AvState.Inert;
            if (!online) { conditions++; blocker = "NO HOST LINK" + Dot + "LAST READING SHOWN"; bt = AvState.Danger; }
            if (row.Superiority <= -20)
            {
                conditions++;
                if (blocker == null)
                {
                    blocker = "ENEMY HOLDS SUPERIORITY" + Dot + c.Word + " " + row.Superiority;
                    bt = row.Superiority <= -60 ? AvState.Danger : AvState.Caution;
                }
            }
            if (blocker != null)
            {
                if (conditions > 1) blocker += Dot + "+" + (conditions - 1) + " MORE";
                blocker = AvStates.Glyph(bt) + blocker;
            }
            c.Alert = blocker ?? ""; c.AlertTone = bt;
            c.Status = !online ? FrontStatus.Offline : conditions > 0 ? FrontStatus.Degraded : FrontStatus.Operational;
            alerts += conditions;

            int pick = -1;
            for (int q = 0; q < row.Queue.Count; q++) if (row.Queue[q].Percent >= 100) { pick = q; break; }
            if (pick < 0 && row.Queue.Count > 0) pick = 0;
            if (pick >= 0)
            {
                FrontQueueRow q = row.Queue[pick];
                bool building = q.Percent >= 100;
                int left = BuildLeft(q, d, now);
                float build = Math.Max(1f, FrontRules.BuildSeconds(q.Id));
                c.Phase = building ? ProgrammePhase.Building : ProgrammePhase.Funding;
                c.Building = FrontWords.Programme(q.Id, q.Kind);
                c.BuildProgress = building ? 1f - left / build : q.Percent / 100f;
                c.BuildNote = building ? FrontRules.Clock(left) + " LEFT" : q.Percent + " % FUNDED";
            }
            else { c.Building = ""; c.BuildNote = ""; }
            v.Cards[i] = c;
        }
        v.FrontsAhead = ahead;
        v.Alerts = alerts;
    }

    private static int BuildLeft(in FrontQueueRow q, FrontStateData d, float now) =>
        (int)Math.Max(0f, Math.Ceiling(q.BuildLeft - (q.Percent >= 100 ? now - d.Now : 0f)));

    public static string StateWord(in CallTile t)
    {
        switch (t.State)
        {
            case CallState.Ready: return "READY";
            case CallState.Armed: return "ARMED";
            case CallState.Pending: return "PENDING";
            case CallState.Offline: return "NO UPLINK";
            case CallState.LowCredit: return LowAlloc(t.StateWord);
            case CallState.Cooldown: return C2Cap.StateWord(t).Replace("COOL ", "COOLDOWN ");
            default: return t.StateWord;
        }
    }

    private static string StampWord(CallState s) =>
        s == CallState.Ready ? "READY" : s == CallState.Armed ? "ARMED" : s == CallState.Pending ? "PENDING" : s == CallState.Cooldown ? "COOLDOWN"
        : s == CallState.Locked ? "LOCKED" : s == CallState.LowCredit ? "LOW AP" : "NO LINK";

    public static void Perks(OpsPageView v, IReadOnlyList<CallTile> tiles)
    {
        v.Perks.Clear();
        int ready = 0;
        foreach (CallTile t in tiles)
        {
            CallRow row; CallSheet.TryGet(t.Id, out row);
            if (t.State == CallState.Ready) ready++;
            v.Perks.Add(new PerkRowView
            {
                Id = t.Id, Front = row.Front, Rung = row.Grade, Code = Code(t.Id), Name = t.Label, RungWord = t.GradeWord, Price = Ap(t.CostText), State = CallsView.RowWord(StateWord(t)), Tone = Ink(t.State),
                Enabled = t.Enabled, Armed = t.State == CallState.Armed, Pending = t.State == CallState.Pending
            });
        }
        v.PerksReady = ready;
        v.PerksTotal = tiles.Count;
    }

    public static AvState Ink(CallState s) =>
        s == CallState.Ready ? AvState.Ready : s == CallState.Armed ? AvState.Caution : s == CallState.Pending ? AvState.Info
        : s == CallState.Offline || s == CallState.LowCredit ? AvState.Danger : AvState.Inert;

    public static void Order(OpsPageView v, IReadOnlyList<CallTile> tiles, AimSource aim, string aimGrid, bool pending, string words,
        SupportActionId? inspected = null)
    {
        v.Armed = false;
        foreach (CallTile t in tiles) if (t.State == CallState.Armed) { v.Armed = true; break; }
        v.Pending = pending;
        string where = aim == AimSource.Pod ? "LOCKED TARGET" : aim == AimSource.Map ? "MAP CLICK" : aim == AimSource.Team ? "SOF TEAM LASER" : "";

        int shown = -1;
        for (int i = 0; i < tiles.Count && shown < 0; i++) if (inspected.HasValue && tiles[i].Id == inspected.Value) shown = i;
        for (int i = 0; i < tiles.Count && shown < 0; i++) if (tiles[i].State == CallState.Armed) shown = i;
        for (int i = 0; i < tiles.Count && shown < 0; i++) if (tiles[i].State == CallState.Ready) shown = i;
        if (shown < 0 && tiles.Count > 0) shown = 0;

        v.PerkStrip = default;
        for (int i = 0; i < v.Perks.Count; i++)
        {
            PerkRowView p = v.Perks[i];
            p.Inspected = i == shown;
            if (p.Armed && where.Length == 0 && CallSheet.NeedsAim(p.Id)) p.State = "AIM REQUIRED";
            v.Perks[i] = p;
        }
        if (shown >= 0)
        {
            CallTile t = tiles[shown];
            CallSheet.TryGet(t.Id, out CallRow row);
            bool isArmed = t.State == CallState.Armed;
            string gate; AvState gt;
            if (isArmed)
            {
                gt = AvState.Caution;
                gate = !CallSheet.NeedsAim(t.Id) ? "NO AIM NEEDED" + Dot + "PRESS FIRE"
                    : where.Length == 0 ? "AIM REQUIRED" + Dot + "LOCK A TARGET OR RIGHT-CLICK THE MAP"
                    : "AIM " + where + (aimGrid.Length > 0 ? Dot + aimGrid : "") + Dot + "FIRE, OR RIGHT-CLICK THE MAP";
            }
            else if (t.State == CallState.Pending) { gt = AvState.Info; gate = "ORDER SENT" + Dot + "WAITING FOR THE HOST"; }
            else if (t.State == CallState.Ready)
            {
                gt = AvState.Ready;

                float power = FrontSuperiority.Power(v.Cards[(int)row.Front].Superiority);
                gate = "READY" + Dot + FrontRules.Clock(PerkPower.Cooldown(CallSheet.Cooldown(row.Tier), power)) + " COOLDOWN AFTER USE" + (t.Reason.Length > 0 ? Dot + t.Reason : "");
            }
            else { gt = Ink(t.State); gate = StateWord(t); }
            v.PerkStrip = new StripView
            {
                Has = true, Id = (int)t.Id, Code = Code(t.Id), Stamp = StampWord(t.State), StampTone = Ink(t.State), Name = t.Label, Meta = t.GradeWord,
                Price = Ap(t.CostText), Brief = Brief(t.Id), Gate = gate, GateTone = gt,
                Primary = isArmed ? "FIRE" : t.State == CallState.Pending ? "WAIT" : "ARM",
                PrimaryEnabled = isArmed ? aim != AimSource.None || !CallSheet.NeedsAim(t.Id) : t.State == CallState.Ready, PrimaryFire = isArmed, DisarmEnabled = v.Armed
            };
        }
        v.Words = words ?? "";
        v.WordsTone = v.Armed ? AvState.Caution : pending ? AvState.Info : C2Cap.StartsNegative(words ?? "") ? AvState.Danger : AvState.Ready;
    }

    public static StripView Idle(string name, string brief, string gate, AvState tone) => new StripView
    {
        Has = true, Name = name, Brief = brief, Gate = gate, GateTone = tone, StampTone = tone, Primary = "ARM", Code = "", Stamp = "", Meta = "", Price = ""
    };

    private static readonly string[] apCache = new string[128];

    public static string Ap(int n)
    {
        if (n < 0) n = 0;
        return n < apCache.Length ? apCache[n] ?? (apCache[n] = n + " AP") : n + " AP";
    }

    public static string Ap(string costText)
    {
        if (string.IsNullOrEmpty(costText)) return "";
        int n = 0, i = 0;
        while (i < costText.Length && i < 6 && costText[i] >= '0' && costText[i] <= '9') n = n * 10 + (costText[i++] - '0');
        return i > 0 ? Ap(n) : costText;
    }

    private static readonly Dictionary<string, string> lowAlloc = new Dictionary<string, string>(8);

    private static string LowAlloc(string needWord)
    {
        needWord ??= "";
        if (lowAlloc.TryGetValue(needWord, out string hit)) return hit;
        string s = "LOW ALLOC" + Dot + needWord.Replace(" ALLOC", " AP");
        if (lowAlloc.Count < 32) lowAlloc[needWord] = s;
        return s;
    }

    private static readonly Dictionary<SupportActionId, string> codes = new Dictionary<SupportActionId, string>(24);

    public static string Code(SupportActionId id)
    {
        if (codes.TryGetValue(id, out string hit)) return hit;
        string n = id.ToString();
        int words = 0;
        for (int i = 0; i < n.Length; i++) if (i == 0 || char.IsUpper(n[i])) words++;
        var sb = new StringBuilder(3);
        if (words == 1) sb.Append(n, 0, Math.Min(3, n.Length));
        else if (words == 2)
        {
            int second = 1;
            while (second < n.Length && !char.IsUpper(n[second])) second++;
            sb.Append(n[0]).Append(n, second, Math.Min(2, n.Length - second));
        }
        else for (int i = 0; i < n.Length && sb.Length < 3; i++) if (i == 0 || char.IsUpper(n[i])) sb.Append(n[i]);
        string code = sb.ToString().ToUpperInvariant();
        if (codes.Count < 64) codes[id] = code;
        return code;
    }

    private static readonly Dictionary<SupportActionId, string> briefs = new Dictionary<SupportActionId, string>
    {
        { SupportActionId.Recon, "RADAR BIRD REVEALS GROUND CONTACTS, STATIC AND MOVING · NEEDS A LIVE UPLINK" },
        { SupportActionId.SatCamera, "OPTICAL BIRD IMAGES THE AIM IN DAYLIGHT, REVEALING UNITS IN ITS WINDOW · LIVE UPLINK" },
        { SupportActionId.Prsm, "ONE OFFBOARD BALLISTIC MISSILE ONTO THE AIM" },
        { SupportActionId.Cruise, "SALVO OF OFFBOARD CRUISE MISSILES ONTO THE AIM · COUNTS AGAINST THE FACTION CAP" },
        { SupportActionId.Artillery, "LASE THE TARGET DURING DESCENT · 40% HIT CHANCE WITHOUT LASER · NEEDS AN UPLINK" },
        { SupportActionId.ElintSweep, "STATION SIGINT LOCATES ENEMY GROUND RADARS THAT ARE EMITTING" },
        { SupportActionId.FlareMissile, "AIRBURST IR COUNTERMEASURE CLOUD AT THE AIM" },
        { SupportActionId.RadarBlind, "HOSTILE RADAR RANGE X0.4 WITHIN 1.5 KM OF THE AIM · 90 S" },
        { SupportActionId.SamNetDown, "HOSTILE SAMS CANNOT LAUNCH WITHIN 3 KM OF THE AIM · 60 S" },
        { SupportActionId.Emp, "HOSTILE RADAR BLACKOUT FOR 30 S · BATTERIES WIDEN THE PULSE" },
        { SupportActionId.JtacMark, "SOF TEAM LASES THE NEAREST HOSTILE AT THE MARK · LASER-GUIDED WEAPONS SEE IT" },
        { SupportActionId.ReconTeam, "SOF TEAM REVEALS ENEMY GROUND UNITS WITHIN 2 KM OF THE AIM FOR 5 MIN · NEEDS A LIVE CAMP" },
        { SupportActionId.Fortify, "REINFORCES A CONTROLLED ZONE WITH DEFENDERS" },
        { SupportActionId.SabotageStrike, "SOF TEAM SABOTAGES THE NEAREST ENEMY ANCHOR WITHIN 1 KM OF THE AIM · A ROLL DECIDES IT · NEEDS A LIVE CAMP" },
        { SupportActionId.Overwatch, "RADAR BIRD FOLLOWS THE MOVING ENEMY GROUND UNITS NEAREST THE AIM FOR 60 S · NEEDS A MOVER WITHIN 3 KM" },
        { SupportActionId.Starfall, "KINETIC BIRD WALKS 3 TO 5 SMALL RODS, 300 M APART, ALONG YOUR LINE THROUGH THE AIM" },
        { SupportActionId.Siphon, "TAKES FUNDS FROM THE STRONGEST ENEMY'S FRONT BUDGETS INTO YOURS · NO AIM NEEDED" },
        { SupportActionId.DirectAction, "A READY SOF TEAM RAIDS THE REVEALED SAM, RADAR OR ENEMY ANCHOR NEAREST THE AIM · 45 S, THEN A ROLL" },
    };

    public static string Brief(SupportActionId id) => briefs.TryGetValue(id, out string text) ? text : "";
}
