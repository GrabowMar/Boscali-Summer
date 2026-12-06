using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using TMPro;

namespace BoscaliSummer.Features.Support.Presentation.Fronts;

internal static class RoomInk
{
    public static readonly Color Plate = Rgb(0x0A1428, 0.97f), Bezel = Rgb(0x4F86C6), Engrave = Rgb(0xEAF1FF), Telemetry = Rgb(0xFFB547),
        ConsoleBody = Rgb(0x050A18, 0.93f), Ice = Rgb(0x6CC8FF), Steel = Rgb(0x9DB4D3);

    public static readonly Color Crt = Rgb(0x04101A, 0.97f), CrtBar = Rgb(0x07202B, 0.98f), Phosphor = Rgb(0x22E6FF), PhosphorDim = Rgb(0x7FB3C4),
        PhosphorInk = Rgb(0xD8F7FF), Trace = Rgb(0xFF5A4F), Hop = Rgb(0xFF3DF2);

    public static readonly Color Typewriter = Rgb(0x221C12), Grease = Rgb(0xE5483C), Khaki = Rgb(0x7B7251),
        Board = Rgb(0x16170F, 0.93f), Gold = Rgb(0xE9C46A), OliveGlass = Rgb(0x1E2014, 0.96f), FieldInk = Rgb(0xEFE6CF), BoardInk = Rgb(0xA89F78);

    // SPACE payload/threat semantic inks and dark label backing plate for 4.5:1 map readability.
    public static readonly Color RadarInk = Rgb(0x38BDF8), OpticalInk = Rgb(0x34D399), KineticInk = Rgb(0xFBBF24),
        AsatInk = Rgb(0xFF4D4D), CorridorInk = Rgb(0xA78BFA), TagPlate = Rgb(0x060D1A, 0.90f);

    // SPACE map overlay: held-airbase pad ring, own-pad keep-out ring, dark (unlinked) satellites and pads.
    public static readonly Color PadRing = Rgb(0x5BE37D), KeepOut = Rgb(0xFF5A4F), DarkSat = Rgb(0x8FA3BF);

    public static Color ForKind(BirdKind kind) => kind switch
    {
        BirdKind.Optical => OpticalInk,
        BirdKind.Radar => RadarInk,
        _ => KineticInk
    };

    public static Color Rgba(float r, float g, float b, float a) => new Color(r, g, b, a);

    public static Color Rgb(uint rgb, float a = 1f) =>
        new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
}

internal static class FrontArt
{
    private const int MaxBytes = 2 << 20;

    public static Texture2D Get(string name) =>
        AssetStore.Texture("BoscaliSummer.Support.Art." + name + ".png", maxBytes: MaxBytes);

    public static RawImage Fill(RectTransform parent, string name, float x, float y, float w, float h, Color tint)
    {
        Texture2D texture = Get(name);
        if (texture == null) return null;
        RawImage raw = FrontKit.Raw(parent, "Art " + name, enabled: true);
        raw.texture = texture;
        raw.color = tint;
        Place(raw, x, y, w, h);
        return raw;
    }

    public static void Place(RawImage raw, float x, float y, float w, float h)
    {
        AvLay.Place(raw.rectTransform, x, y, w, h);
        float art = (float)raw.texture.width / raw.texture.height, box = w / Mathf.Max(1f, h);
        raw.uvRect = box > art ? new Rect(0f, 0.5f - art / box * 0.5f, 1f, art / box) : new Rect(0.5f - box / art * 0.5f, 0f, box / art, 1f);
    }

    public static void Ground(RectTransform box, string name, Color tint)
    {
        Vector2 size = box.rect.size;
        RawImage raw = Fill(box, name, 1f, FrontKit.HeaderH + 1f, size.x - 2f, size.y - FrontKit.HeaderH - 8f, tint);
        if (raw != null) raw.transform.SetSiblingIndex(1);
    }

    public static string Emblem(Front f) => f == Front.Space ? "ops_emblem_space" : f == Front.Cyber ? "ops_emblem_cyber" : "ops_emblem_sof";
}

internal static class FrontPointer
{
    public static Vector2 Position => Input.mousePosition;
    public static bool Held(int button) => Input.GetMouseButton(button);
    public static bool Down(int button) => Input.GetMouseButtonDown(button);
    public static bool Up(int button) => Input.GetMouseButtonUp(button);
    public static float Wheel => Input.mouseScrollDelta.y;
    public static bool Escape => Input.GetKeyDown(KeyCode.Escape);
}

internal readonly struct ColumnTab
{
    public readonly string Label;
    public readonly AvIcon Icon;
    public readonly RectTransform Panel, ArtTarget;
    public ColumnTab(string label, AvIcon icon, RectTransform panel, RectTransform artTarget = null)
    {
        Label = label; Icon = icon; Panel = panel; ArtTarget = artTarget != null ? artTarget : panel;
    }
}

internal interface IFrontRoom
{
    void Build(RectTransform hero, float w, float h, RectTransform column, float cw, float ch);

    IReadOnlyList<ColumnTab> Column { get; }

    int TakeTab();
    void Paint(FrontRoomView v);

    bool Tick(UnityEngine.Vector2 mouse);

    BoscaliSummer.Core.Ui.CursorShape Cursor(UnityEngine.Vector2 mouse);

    bool CancelMode();

    void EndPicks();
}

internal static class FrontPanels
{
    private const int Chip = 25;

    public static FrontOfferView OfferOf(FrontRoomView v, ProgrammeId id)
    {
        foreach (FrontOfferView o in v.Offers) if (o.Id == id) return o;
        return new FrontOfferView { Id = id, Refusal = "WAITING FOR THE HOST" };
    }

    public static bool QueueRow(FrontRoomView v, ushort row, out FrontQueueView q)
    {
        foreach (FrontQueueView r in v.Queue) if (r.Row == row) { q = r; return true; }
        q = default;
        return false;
    }

    public static int ChipAp(in FrontQueueView q)
    {
        if (q.Building) return 0;
        int total = Mathf.RoundToInt(q.Cost);
        return ChipFor(total - Mathf.Min(total, Mathf.RoundToInt(q.Cost * q.Progress)));
    }

    public static int ChipFor(int need) => need <= 0 ? 0 : Mathf.Min(Chip, Mathf.CeilToInt(need / FrontRules.DonateRate));

    public static string Pays(int ap) => ap + " AP → " + Mathf.RoundToInt(ap * FrontRules.DonateRate) + " FUNDS";

    public static void Donate(FrontController actions, Front front, FrontRoomView v, ushort row)
    {
        actions.Touch();
        if (v != null && QueueRow(v, row, out FrontQueueView q) && ChipAp(q) > 0) actions.Donate(front, row, ChipAp(q));
    }

    public static bool SetChipIn(AvControl button, FrontRoomView v, in FrontQueueView q, bool fullLabel = false)
    {
        int ap = ChipAp(q);
        FrontKit.Show(button, ap > 0);
        if (ap <= 0) return false;
        OpsKit.Label(button, fullLabel ? "CHIP IN · " + Pays(ap) : "CHIP " + ap);
        OpsKit.Enable(button, v != null && v.Allocation >= ap);
        return true;
    }

    public static void BindButton(AvControl button, string label, bool enabled, bool latched, string help)
    {
        OpsKit.Label(button, label);
        OpsKit.Enable(button, enabled);
        button.Latched = latched;
        if (help != null && button.Help != help) button.Help = help;
    }

    public static void BindChipIn(AvControl button, int chipAp, int allocation,
        string help = "Optional: speed it up with your allocation. Front funds pay for it anyway.") =>
        BindButton(button, "CHIP IN · " + Pays(chipAp), allocation >= chipAp, false, help);

    public static void BuildCardState(FrontRoomView v, ushort row, float rawProgress, int buildLeft,
        string buildPrefix, string upInPrefix, string upInSuffix,
        out int chipAp, out bool building, out string stateWord, out string lineA, out string lineB)
    {
        building = QueueRow(v, row, out FrontQueueView q) && q.Building;
        int total = Mathf.RoundToInt(q.Cost);
        int funded = building ? total : Mathf.Min(total, Mathf.RoundToInt(q.Cost * q.Progress));
        chipAp = ChipAp(q);
        stateWord = building ? Clocked(buildPrefix, buildLeft) : "FUNDING " + Mathf.RoundToInt(Mathf.Clamp01(rawProgress) * 100f) + " %";
        lineA = building ? Clocked(upInPrefix, buildLeft, AnyMoment) + upInSuffix : funded + " / " + total + " FUNDS";
        lineB = building ? "" : "FRONT FUNDS PAY IT · CHIP IN SPEEDS IT UP";
    }

    public static string HintLine(bool armed, string pickWords, string pickMiss, string why, string verb, string offer,
        Color missInk, Color activeInk, Color idleInk, out Color ink)
    {
        ink = armed && pickMiss.Length > 0 ? missInk : armed || why.Length > 0 ? activeInk : idleInk;
        return armed ? pickWords : why.Length > 0 ? verb + " · " + why : offer;
    }

    public static string Clocked(string prefix, int left, string done = "ROLLING OUT") => left > 0 ? prefix + FrontKit.Clock(left) : done;

    public const string AnyMoment = "ANY MOMENT NOW";

    public static bool SameName(string by, string callsign)
    {
        if (string.IsNullOrEmpty(by) || callsign == null) return false;
        string mine = Domain.Space.SpaceWire.Clean(callsign, Domain.Space.SpaceReply.MaxClaimant).Trim();
        if (mine.Length > FrontWire.MaxName) mine = mine.Substring(0, FrontWire.MaxName);
        return string.Equals(by, mine, StringComparison.OrdinalIgnoreCase);
    }

    public static string LockWord(bool mine, string by, float left) =>
        mine ? "HELD BY YOU · " + FrontKit.Clock(left) : "LOCKED · " + (string.IsNullOrEmpty(by) ? "?" : by) + " · " + FrontKit.Clock(left);

    public static string Describe(Front f, FrontDirective d)
    {
        switch (f)
        {
            case Front.Space:
                return d == FrontDirective.Recon ? "Radar and optical passes over the front; contacts reveal themselves."
                    : d == FrontDirective.Strike ? "Keeps the kinetic bird ready and marks high-value targets."
                    : "Hardens the pads and rephases the satellites to dodge ASAT.";
            case Front.Cyber:
                return d == FrontDirective.Defend ? "Hunts intrusions and protects the data centers."
                    : d == FrontDirective.Balanced ? "Splits effort between hunting intrusions and probing SAM nodes."
                    : "Hops SAM and radar nodes and burns them near friendly pilots.";
            default:
                return d == FrontDirective.Recon ? "Teams sweep the ground near the front."
                    : d == FrontDirective.Sabotage ? "Hunts enemy anchors: uplinks, trucks, launch sites."
                    : "Seizes buildings and keeps them.";
        }
    }
}

internal sealed class FrontFundsBar
{
    private readonly TMP_Text funds, alloc;
    private readonly Color bright, dim;

    public FrontFundsBar(RectTransform parent, FrontSkin skin, float x, float w, Color bright, Color dim)
    {
        this.bright = bright; this.dim = dim;
        funds = FrontKit.Mono(parent, "Funds", x + 2f, 26f, w * 0.64f, 20f, 11.5f, TextAlignmentOptions.MidlineLeft, true);
        alloc = FrontKit.Mono(parent, "Alloc", x + w * 0.64f, 26f, w * 0.36f - 2f, 20f, 10.5f, TextAlignmentOptions.MidlineRight);
        skin.Add(() => alloc.color = this.dim);
    }

    public void Paint(FrontRoomView v)
    {
        FrontRow r = v.Row;
        bool wait = FrontViews.IsWaiting(r);
        FrontKit.Set(funds, wait ? "FRONT FUNDS — · WAITING FOR THE HOST" : "FRONT FUNDS " + r.Budget + " · +" + v.FundsRate + " / MIN · CAP " + (int)FrontRules.BudgetCap,
            wait ? dim : bright);
        FrontKit.Set(alloc, "YOUR ALLOCATION " + v.Allocation + " AP", dim);
    }
}

internal sealed class FrontStandingOrders
{
    private readonly Front front;
    private readonly FrontDirective[] directives;
    private readonly AvControl[] buttons;
    private readonly TMP_Text orderLock, orderLine;
    private readonly Color bright, dim, accent;

    public FrontStandingOrders(RectTransform parent, FrontSkin skin, FrontController actions, Front front,
        FrontDirective[] directives, float secX, float secW, float cardX, float cardW, float orderY,
        Color bright, Color dim, Color accent, Action touch = null)
    {
        this.front = front; this.directives = directives; this.bright = bright; this.dim = dim; this.accent = accent;
        TMP_Text head = FrontKit.Mono(parent, "OrderHead", secX + 10f, orderY + 5f, 178f, 18f, 11.5f, TextAlignmentOptions.MidlineLeft, true, 1f);
        head.text = "STANDING ORDERS";
        orderLock = FrontKit.Mono(parent, "OrderLock", secX + secW * 0.45f, orderY + 5f, secW * 0.55f - 10f, 18f, 10.5f, TextAlignmentOptions.MidlineRight);
        float ow = (cardW - 12f) / 3f;
        string locks = ((int)FrontRules.LockSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        buttons = new AvControl[directives.Length];
        for (int i = 0; i < directives.Length; i++)
        {
            FrontDirective d = directives[i];
            buttons[i] = FrontKit.Button(parent, FrontRules.Name(d), cardX + i * (ow + 6f), orderY + 30f, ow, 24f, accent,
                () => { touch?.Invoke(); actions.Touch(); actions.SetDirective(front, d); },
                FrontRules.Name(d) + ": " + FrontPanels.Describe(front, d) + " The directors follow it when nobody is driving. Free for any pilot on your side; a " + locks + " s lock follows.");
        }
        orderLine = FrontKit.Mono(parent, "OrderLine", cardX + 2f, orderY + 60f, cardW - 4f, 16f, 10.5f, TextAlignmentOptions.MidlineLeft);
        TMP_Text orderNote = FrontKit.Mono(parent, "OrderNote", cardX + 2f, orderY + 80f, cardW - 4f, 16f, 10f, TextAlignmentOptions.MidlineLeft);
        orderNote.text = "WHEN NOBODY IS DRIVING · ANY PILOT ON YOUR SIDE MAY CHANGE IT";
        skin.Add(() => { head.color = this.accent; orderNote.color = this.dim; });
    }

    public void Paint(FrontRoomView v)
    {
        FrontRow r = v.Row;
        bool wait = FrontViews.IsWaiting(r);
        float left = r.DirectiveLockUntil - v.Now;
        bool locked = !wait && left > 0f, blocked = locked && !FrontPanels.SameName(r.DirectiveBy, v.Callsign);
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i].Latched = !wait && r.Directive == directives[i];
            OpsKit.Enable(buttons[i], !wait && !blocked);
        }
        FrontKit.Set(orderLock, wait ? "WAITING FOR HOST" : locked ? FrontPanels.LockWord(!blocked, r.DirectiveBy, left) : FrontRules.Name(r.Directive) + " ACTIVE", locked ? accent : dim);
        FrontKit.Set(orderLine, FrontKit.Fit(orderLine, wait ? "WAITING FOR THE HOST" : "> " + FrontPanels.Describe(front, r.Directive).ToUpperInvariant(), 10.5f), bright);
    }
}

internal sealed class FrontVector : MaskableGraphic
{
    private readonly List<Vector2> pos = new List<Vector2>(2048);
    private readonly List<Color32> col = new List<Color32>(2048);
    private readonly List<int> idx = new List<int>(4096);

    public static FrontVector Add(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<FrontVector>();
        g.raycastTarget = false;
        return g;
    }

    public void Clear() { pos.Clear(); col.Clear(); idx.Clear(); }

    public void Flush() => SetVerticesDirty();

    private int V(Vector2 p, Color c) { pos.Add(p); col.Add(c); return pos.Count - 1; }

    public void Tri(Vector2 a, Vector2 b, Vector2 c, Color k)
    {
        int i = V(a, k); V(b, k); V(c, k);
        idx.Add(i); idx.Add(i + 1); idx.Add(i + 2);
    }

    public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color k) { Tri(a, b, c, k); Tri(a, c, d, k); }

    public void Grad(float x, float y, float w, float h, Color tl, Color tr, Color br, Color bl)
    {
        int i = V(new Vector2(x, y), tl); V(new Vector2(x + w, y), tr); V(new Vector2(x + w, y + h), br); V(new Vector2(x, y + h), bl);
        idx.Add(i); idx.Add(i + 1); idx.Add(i + 2); idx.Add(i); idx.Add(i + 2); idx.Add(i + 3);
    }

    public void Rect(float x, float y, float w, float h, Color k) =>
        Quad(new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h), k);

    public void Frame(float x, float y, float w, float h, float t, Color k)
    {
        Rect(x, y, w, t, k); Rect(x, y + h - t, w, t, k); Rect(x, y, t, h, k); Rect(x + w - t, y, t, h, k);
    }

    public void DashRect(float x, float y, float w, float h, float t, Color k, float dash = 4f, float gap = 3f)
    {
        Dashed(new Vector2(x, y), new Vector2(x + w, y), t, k, dash, gap);
        Dashed(new Vector2(x + w, y), new Vector2(x + w, y + h), t, k, dash, gap);
        Dashed(new Vector2(x + w, y + h), new Vector2(x, y + h), t, k, dash, gap);
        Dashed(new Vector2(x, y + h), new Vector2(x, y), t, k, dash, gap);
    }

    public void Hex(Vector2 p, float r, Color k, float w = 1.4f, bool dashed = false, float dash = 3f, float gap = 2f)
    {
        for (int i = 0; i < 6; i++)
        {
            float a0 = Mathf.PI / 3f * i, a1 = Mathf.PI / 3f * (i + 1);
            Vector2 p0 = p + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r;
            Vector2 p1 = p + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r;
            if (dashed) Dashed(p0, p1, w, k, dash, gap);
            else Line(p0, p1, w, k);
        }
    }

    public void Line(Vector2 a, Vector2 b, float w, Color k)
    {
        Vector2 d = b - a;
        if (d.sqrMagnitude < 1e-6f) return;
        Vector2 n = new Vector2(-d.y, d.x).normalized * (w * 0.5f);
        Quad(a + n, b + n, b - n, a - n, k);
    }

    public void Dashed(Vector2 a, Vector2 b, float w, Color k, float dash, float gap)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 1e-3f) return;
        Vector2 u = d / len;
        for (float s = 0f; s < len; s += dash + gap) Line(a + u * s, a + u * Mathf.Min(len, s + dash), w, k);
    }

    public void Polyline(IList<Vector2> pts, float w, Color k, bool closed = false)
    {
        for (int i = 1; i < pts.Count; i++) Line(pts[i - 1], pts[i], w, k);
        if (closed && pts.Count > 2) Line(pts[pts.Count - 1], pts[0], w, k);
    }

    public void Ring(Vector2 c, float r, float w, Color k, int seg = 56, float dash = 0f, float gap = 0f)
    {
        Vector2 prev = c + new Vector2(r, 0f);
        for (int i = 1; i <= seg; i++)
        {
            float a = 2f * Mathf.PI * i / seg;
            Vector2 next = c + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
            if (dash <= 0f || (i / 2) % 2 == 0) Line(prev, next, w, k);
            prev = next;
        }
    }

    public void Disc(Vector2 c, float r, Color k, int seg = 40)
    {
        int hub = V(c, k);
        for (int i = 0; i <= seg; i++)
        {
            float a = 2f * Mathf.PI * i / seg;
            V(c + new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r), k);
        }
        for (int i = 0; i < seg; i++) { idx.Add(hub); idx.Add(hub + 1 + i); idx.Add(hub + 2 + i); }
    }

    public void Diamond(Vector2 c, float r, Color k) =>
        Quad(c + new Vector2(0f, -r), c + new Vector2(r, 0f), c + new Vector2(0f, r), c + new Vector2(-r, 0f), k);

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = rectTransform.rect;
        for (int i = 0; i < pos.Count; i++)
            vh.AddVert(new Vector3(r.xMin + pos[i].x, r.yMax - pos[i].y, 0f), col[i], Vector4.zero);
        for (int i = 0; i + 2 < idx.Count; i += 3) vh.AddTriangle(idx[i], idx[i + 1], idx[i + 2]);
    }
}

internal static class FeedInk
{
    internal static Color Class(ProbableClass c) =>
        c == ProbableClass.Hostile ? OpsInk.Rail(AvState.Danger)
        : c == ProbableClass.Friendly ? OpsInk.Rail(AvState.Ready)
        : c == ProbableClass.Neutral ? OpsInk.Rail(AvState.Info) : OpsInk.Rail(AvState.Caution);
}

internal sealed class FeedBracket
{
    private const float Hit = 36f, Box = 22f;
    private readonly RectTransform root;
    private readonly AvFrame outline;
    private readonly TMP_Text label;
    private readonly Image hitArea;
    private readonly AvHit hit;
    private int id;
    private bool selected, marked;
    private ProbableClass cls;

    public FeedBracket(RectTransform parent, int index, Action<int> select)
    {
        root = AvLay.Child(parent, "Bracket " + index);
        AvLay.Place(root, 0f, 0f, Hit, Hit);
        hitArea = AvLay.Solid(root, "Hit", Color.clear);
        AvLay.Fill(hitArea.rectTransform);
        hitArea.raycastTarget = true;
        hit = hitArea.gameObject.AddComponent<AvHit>();
        hit.Click = e => { if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) select(id); };
        outline = AvFrame.Add(root, "Outline", default(AvChamfer));
        outline.Fill = false;
        outline.Stroke = 1.4f;
        outline.Bracket = 5f;
        outline.raycastTarget = false;
        AvLay.Place(outline.rectTransform, (Hit - Box) * 0.5f, (Hit - Box) * 0.5f, Box, Box);
        label = OpsText.Line(root, "Label", AvTextRole.Micro, TextAlignmentOptions.Top);
        label.fontSizeMin = AvTokens.FontMicro;
        AvLay.Place(label.rectTransform, -30f, Hit - 6f, Hit + 60f, 14f);
        label.enableWordWrapping = false;
        root.gameObject.SetActive(false);
    }

    public void Hide() { if (root.gameObject.activeSelf) root.gameObject.SetActive(false); }

    public void Paint(in FeedBracketView b, float x, float y, float pictureW, bool clickable = true)
    {
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (hit.Interactable != clickable) hit.Interactable = clickable;
        id = b.Id; selected = b.Selected; marked = b.Marked; cls = b.Class;
        AvLay.Place(root, x - Hit * 0.5f, y - Hit * 0.5f, Hit, Hit);

        float lw = Hit + 60f, left = x - Hit * 0.5f;
        AvLay.Place(label.rectTransform, Mathf.Clamp(-30f, 2f - left, Mathf.Max(2f - left, pictureW - 2f - lw - left)), Hit - 6f, lw, 14f);
        AvText.Set(label, b.Label);
        Restyle();
    }

    public void Restyle()
    {
        if (outline == null) return;
        Color ink = selected ? OpsInk.Rail(AvState.Danger) : marked ? OpsInk.Rail(AvState.Ready) : FeedInk.Class(cls);
        outline.StrokeColor = ink;
        outline.BracketColor = ink;
        outline.Stroke = selected || marked ? 2.2f : 1.4f;
        outline.SetVerticesDirty();
        label.color = selected ? OpsInk.Word(AvState.Danger) : AvInk.Ink;
    }
}
