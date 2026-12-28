using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Shows the centre warning banner (missile, pull up, fire, engine out), the LOCKED or BINGO caution chip, shot result
/// callouts, the ring of missile arrows and lock diamond, and the break X.
/// </summary>
internal sealed class CombatAlerts
{
    private const int RingMax = 3, Tracked = 8; // shortcut: never more than 8 missiles inbound at once; raise Tracked (32 at most, the taken mask) if a fight shows more.

    internal const float CalloutDown = 120f;

    private const float BaselineDrop = 0.25f;
    private const float IconGap = 8f, WordSpacing = 10f, CallPad = 6f, BoxHalfH = 17f;
    private const float BreakXHalfSpan = 96f, BreakXCenterGap = 20f;
    private const float DodgeGap = 4f, LabelGap = 2f;

    private sealed class RingSlot
    {
        public TextMeshProUGUI Text;
        public ulong Key;
        public float W;
    }

    private RectTransform canvasRoot, root, ring, line, chip, callout;
    private TMP_FontAsset font;
    private Material fontMaterial;
    private TextMeshProUGUI kindWord, ttiWord, middle, call, chipWord, calloutWord;
    private TMP_Text calloutIcon;

    private float kindW, ttiW, middleW, callW, chipW, stickyContent;

    private string middleShown = "", chipName;
    private CanvasGroup calloutGroup;
    private AvVector lineLines, chipLines, ringLines, calloutLines;
    private AvPool<RingSlot> ringPool;
    private float lastK;

    private readonly AlertBoard board = new AlertBoard();
    private AlertInputs inputs;
    private readonly char[] buf = new char[96], ttiBuf = new char[8], ringBuf = new char[24];
    private bool on, underWord;
    private int kindKey = -1, ttiKey = int.MinValue, chipKey = -1, detailKey, calloutVersion = -1, calloutLook = -1, ledgerVersion = -1;
    private float lastCalled = float.PositiveInfinity;

    private readonly Missile[] missiles = new Missile[Tracked];
    private readonly int[] numbers = new int[Tracked];
    private readonly int[] missileSides = new int[Tracked];
    private readonly float[] ttis = new float[Tracked];
    private readonly float[] labelX0 = new float[RingMax], labelX1 = new float[RingMax], labelY = new float[RingMax];
    private int lockSide;

    internal bool Shown => root != null && root.gameObject.activeSelf;

    /// <summary>The banner or chip drawn this frame (reference px from the centre, y up); zero width when the lane is empty. AR labels keep out of it.</summary>
    internal static Rect LaneBox { get; private set; }

    private const PlateCut Cut = PlateCut.BottomLeft;

    private static bool IsCockpitFirstPerson()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.currentState != cam.cockpitState) return false;
        if (ExternalHudEnabler.IsOwnAircraftExternalView(out _)) return false;
        if (MissileCam.IsOwnMissileView(out _, out _)) return false;
        return true;
    }

    public bool Ensure()
    {
        if (root != null && ring != null && canvasRoot != null) return true;
        if (root != null) Object.Destroy(root.gameObject);
        if (ring != null) Object.Destroy(ring.gameObject);
        root = ring = null;
        if (!HudLayer.Ensure()) return false;
        canvasRoot = (RectTransform)HudLayer.HudCanvas.transform;
        VanillaHudStyle.TryHudFont(out font, out fontMaterial);

        root = HudUi.CenterHolder(HudLayer.Alerts, "BoscaliCombatAlerts");

        ring = HudUi.CenterHolder(HudLayer.Motion, "BoscaliThreatRing");
        ringLines = AvVector.CreateHud(ring, "Ring", 256);
        ringPool = new AvPool<RingSlot>(() =>
        {
            TextMeshProUGUI label = Word(ring, "RingLabel", TopCentre.ValuePt, true, 0f, 2f);
            label.rectTransform.sizeDelta = new Vector2(112f, TopCentre.ValuePt * 1.5f);
            return new RingSlot { Text = label };
        }, (s, active) => AvBind.Active(s.Text, active), initialCapacity: RingMax, maxCapacity: RingMax);
        ringPool.BeginFrame();
        for (int i = 0; i < RingMax; i++) ringPool.Rent();
        ringPool.BeginFrame();
        ringPool.EndFrame();

        line = HudUi.CenterHolder(root, "Line");
        lineLines = AvVector.CreateHud(line, "Lines", 24);
        kindWord = Word(line, "Kind", TopCentre.WarnPt, true, 0f, NativeType.WarningTracking);
        ttiWord = Word(line, "Tti", TopCentre.NamePt, true, 0f);
        middle = Word(line, "Detail", TopCentre.DetailPt, true, 0f);
        middle.overflowMode = TextOverflowModes.Ellipsis;
        call = Word(line, "Call", TopCentre.NamePt, true, 1f);

        chip = HudUi.CenterHolder(root, "Chip");
        chipLines = AvVector.CreateHud(chip, "Lines", 16);
        chipWord = Word(chip, "Word", TopCentre.DetailPt, true, 0f);

        callout = HudUi.CenterHolder(root, "Callout");
        calloutGroup = HudUi.QuietGroup(callout.gameObject);
        calloutLines = AvVector.CreateHud(callout, "Lines", 16);
        calloutWord = Text(callout, "Word", TopCentre.NamePt, WordSpacing, bold: true);
        calloutIcon = Icon(callout, TopCentre.NamePt);

        line.gameObject.SetActive(false);
        chip.gameObject.SetActive(false);
        callout.gameObject.SetActive(false);
        root.gameObject.SetActive(false);
        ring.gameObject.SetActive(false);
        lastK = 0f;
        kindKey = chipKey = calloutVersion = calloutLook = -1;
        ttiKey = int.MinValue;
        detailKey = 0;
        middleShown = "";
        return true;
    }

    public void Read(bool show, Aircraft aircraft, BoardFrame frame, ThreatWatch threats, float now)
    {
        if (!show || aircraft == null)
        {
            if (on) board.Reset();
            on = false;
            return;
        }
        if (!on)
        {
            on = true;
            lastCalled = now;
            ledgerVersion = -1;
        }
        inputs = default;
        inputs.Missiles = frame.Threat.Missiles;
        inputs.MissileTtiS = float.NaN;
        if (frame.ContactCount > 0 && frame.Contacts[0].Kind == ThreatKind.Missile)
        {
            ThreatContact c = frame.Contacts[0];
            inputs.Seeker = c.Seeker;
            inputs.MissileTtiS = c.TtiS;
        }
        float radarAlt = aircraft.radarAlt, climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        inputs.PullUp = AlertBoard.PullUp(HudCues.Terrain(radarAlt, climb), climb, aircraft.gearState == LandingGear.GearState.LockedExtended);
        inputs.GroundS = climb < 0f ? radarAlt / -climb : float.NaN;
        inputs.Fire = (frame.Damage.Flags & DamageFlags.Fire) != 0;
        inputs.Engines = frame.Damage.Engines;
        inputs.EnginesOut = frame.Damage.EnginesOut;
        inputs.Locked = threats.TryLock(now, out _, out inputs.LockName);
        inputs.Bingo = frame.Fuel.Valid && frame.Fuel.Bingo;
        board.Update(inputs.Raised, now);
        if (root != null && board.Banner(now, out AlertKind kind)) WriteDetail(kind);
        WatchShots(now);
    }

    public void Frame(Aircraft aircraft, HudBoard boardBox, float now)
    {
        if (root == null) return;
        bool show = on && aircraft != null;
        bool hmdCockpit = show && IsCockpitFirstPerson();
        if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
        if (ring != null && ring.gameObject.activeSelf != hmdCockpit) ring.gameObject.SetActive(hmdCockpit);
        LaneBox = default;
        if (!show)
        {
            TopCentre.LineUp = TopCentre.WarningUp = false;
            return;
        }

        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) return;
        if (k != lastK)
        {
            root.localScale = new Vector3(k, k, 1f);
            if (ring != null) ring.localScale = new Vector3(k, k, 1f);
            lastK = k;
        }
        HudTokens t = VanillaHudStyle.Tokens;
        PaintLine(now, 1080f, boardBox, t);
        PaintChip(now, 1080f, boardBox, t);
        PaintCallout(now, t);
    }

    private static float Shift(HudBoard boardBox, float width, float height)
    {
        float top = TopCentre.LineTop - TopCentre.Lift;
        return boardBox != null && boardBox.TryGetLaneBox(top * Screen.height / HudZones.RefHeight, out float l, out float t, out float r, out float bt)
            ? TopCentre.LaneShift(Screen.width, Screen.height, width, top, height, l, t, r, bt) : 0f;
    }

    private void PaintLine(float now, float h, HudBoard boardBox, in HudTokens t)
    {
        bool up = board.Banner(now, out AlertKind kind);
        if (line.gameObject.activeSelf != up) line.gameObject.SetActive(up);
        TopCentre.LineUp = up;
        TopCentre.WarningUp = up && AlertBoard.IsWarning(kind);
        if (!up) { kindKey = -1; return; }

        float wordPt = TopCentre.WarnPt, height = TopCentre.LineHeight;
        // The look is in the key: a style switch resizes and re-measures the word.
        int key = (int)kind + AlertBoard.Count * HudLooks.Version;
        if (key != kindKey)
        {
            kindKey = key;
            kindWord.fontSize = wordPt;
            kindWord.characterSpacing = NativeType.WarningTracking;
            kindWord.text = AlertText.Word(kind);
            kindW = kindWord.GetPreferredValues(kindWord.text).x;
            stickyContent = 0f;
            detailKey = 0;
            WriteDetail(kind);
        }
        bool warning = AlertBoard.IsWarning(kind);
        float tti = kind == AlertKind.Missile ? inputs.MissileTtiS : kind == AlertKind.PullUp ? inputs.GroundS : float.NaN;
        int seconds = float.IsFinite(tti) ? Mathf.CeilToInt(Mathf.Clamp(tti, 0f, 99f)) : -1;
        if (seconds != ttiKey)
        {
            ttiKey = seconds;
            int n = seconds < 0 ? 0 : AvNumFormat.Append(ttiBuf, AvNumFormat.Write(ttiBuf, 0, seconds, 0), "S");
            ttiWord.SetText(ttiBuf, 0, n);
            ttiW = n > 0 ? ttiWord.preferredWidth : 0f;
        }
        string wanted = detailText;
        if (middleShown != wanted)
        {
            middleShown = wanted;
            middle.text = wanted;
            middleW = wanted.Length > 0 ? middle.GetPreferredValues(wanted).x : 0f;
        }
        float ttiRun = ttiW > 0f ? TopCentre.WordGap + ttiW : 0f, callBox = callW > 0f ? callW + CallPad * 2f : 0f;
        float head = kindW + ttiRun + (callBox > 0f ? TopCentre.CallGap + callBox : 0f);
        float content = head + (middleW > 0f ? TopCentre.WordGap + middleW : 0f);
        if (content > stickyContent) stickyContent = content;
        float boxW = TopCentre.BoxWidth(stickyContent), x = Shift(boardBox, boxW, height);
        float left = x - boxW * 0.5f, right = x + boxW * 0.5f, textLeft = left + TopCentre.Pad;
        float top = Dodge(h * 0.5f - TopCentre.LineTop + TopCentre.Lift, height, left, right), bottom = top - height;
        LaneBox = Rect.MinMaxRect(left, bottom, right, top);
        float rowY = top - height * 0.5f + 2f;
        float detailX = textLeft + kindW + ttiRun + TopCentre.WordGap;
        float detailY = rowY - (wordPt - TopCentre.DetailPt) * BaselineDrop;
        float room = Mathf.Max(0f, TopCentre.MiddleRoom(boxW, kindW + ttiRun, callBox));
        Place(kindWord.rectTransform, textLeft, rowY, kindW + 8f, wordPt * 1.5f);
        Place(ttiWord.rectTransform, textLeft + kindW + TopCentre.WordGap, rowY - (wordPt - TopCentre.NamePt) * BaselineDrop, ttiW + 8f, TopCentre.NamePt * 1.5f);
        Place(middle.rectTransform, detailX, detailY, Mathf.Min(middleW + 8f, room), TopCentre.DetailPt * 1.5f);
        Place(call.rectTransform, right - TopCentre.Pad - CallPad, rowY, callW + 8f, TopCentre.NamePt * 1.5f);
        Color tone = warning ? t.Warning : t.Caution;
        Ink(kindWord, tone);
        Ink(ttiWord, tone);
        // The whole line takes the alert's colour; only the action key (FLARE) stands apart in Hi.
        Ink(middle, tone);
        Ink(call, t.Hi);

        AvQuadBuffer b = lineLines.Buffer;
        b.Clear();
        Rgba ink = warning ? t.WarningRgba : t.CautionRgba;
        float flash = AvMotion.ReducedMotion || AlertText.Lit(kind, now - board.Since(kind), tti) ? 1f : HudFlash.OffAlpha;
        HudPlate.Fill(b, left, bottom, right, top, warning ? HudPlate.NavyWarn : HudPlate.Navy, Cut);
        HudPlate.Frame(b, left, bottom, right, top, warning ? 2f : 1f, ink.WithAlpha(flash), Cut);
        if (callBox > 0f) HudPlate.Frame(b, right - TopCentre.Pad - callBox, rowY - BoxHalfH, right - TopCentre.Pad, rowY + BoxHalfH, 2f, t.HiRgba);

        float share = AlertText.Countdown(kind, inputs);
        if (!float.IsNaN(share))
        {
            float run = boxW - TopCentre.Pad * 2f;
            AvStrokes.Fill(b, textLeft, bottom + 4f, run, 3f, ink.WithAlpha(HudInk.LineLow));
            AvStrokes.Fill(b, textLeft, bottom + 4f, run * share, 3f, ink);
        }
        lineLines.Commit();
    }

    private void PaintChip(float now, float h, HudBoard boardBox, in HudTokens t)
    {
        AlertKind kind = default;
        bool shown = !TopCentre.LineUp && !TopCentre.CardUp && board.Chip(now, out kind);
        if (chip.gameObject.activeSelf != shown) chip.gameObject.SetActive(shown);
        if (!shown) { chipKey = -1; return; }
        if ((int)kind != chipKey || (kind == AlertKind.Locked && !ReferenceEquals(inputs.LockName, chipName)))
        {
            chipKey = (int)kind;
            chipName = inputs.LockName;
            string text = Join(AlertText.Word(kind), new string(buf, 0, AlertText.Detail(buf, kind, inputs)));
            chipWord.text = text;
            chipW = chipWord.GetPreferredValues(text).x;
        }
        float boxW = TopCentre.BoxWidth(chipW), left = Shift(boardBox, boxW, TopCentre.ChipHeight) - boxW * 0.5f, right = left + boxW;
        float top = Dodge(h * 0.5f - TopCentre.LineTop + TopCentre.Lift, TopCentre.ChipHeight, left, right), bottom = top - TopCentre.ChipHeight;
        LaneBox = Rect.MinMaxRect(left, bottom, right, top);
        Place(chipWord.rectTransform, left + TopCentre.Pad, top - TopCentre.ChipHeight * 0.5f, chipW + 8f, TopCentre.DetailPt * 1.5f);
        Ink(chipWord, t.Caution);
        AvQuadBuffer b = chipLines.Buffer;
        b.Clear();
        HudPlate.Fill(b, left, bottom, right, top, HudPlate.Navy, Cut);
        HudPlate.Frame(b, left, bottom, right, top, 1f, t.CautionRgba, Cut);
        chipLines.Commit();
    }

    // V5: the lane steps down under the game's top-centre text it would cover: the target arrow's word (target above), then the RANK popup.
    private float Dodge(float top, float height, float left, float right)
    {
        if (!(Screen.height > 0)) return top;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        TextMeshProUGUI word = hud != null ? hud.targetText : null;
        float below = top;
        Bounds tb = word != null && word.isActiveAndEnabled ? word.textBounds : default;
        // TMP's bounds stay inverted until it lays the word out: skip that frame rather than dodge the whole screen.
        // The wider release margin keeps an arrow resting at the banner's edge from bouncing it.
        if (tb.size.x > 0f && tb.size.y > 0f)
            below = Under(word.rectTransform, tb.min, tb.max, top, height, left, right, underWord ? 24f : DodgeGap);
        underWord = below < top;
        KillDisplay kills = SceneSingleton<KillDisplay>.i;
        UnityEngine.UI.Image rank = kills != null ? kills.rankBackground : null;
        if (rank == null || !rank.isActiveAndEnabled) return below;
        Rect r = rank.rectTransform.rect;
        return Under(rank.rectTransform, r.min, r.max, below, height, left, right, DodgeGap);
    }

    /// <summary>The lane's top (reference px, y up) moved under a game block (its local min/max on a screen-space canvas) when the two would touch.</summary>
    private static float Under(RectTransform block, Vector2 min, Vector2 max, float top, float height, float left, float right, float sideGap)
    {
        Vector3 a = block.TransformPoint(min), c = block.TransformPoint(max);
        float s = 1080f / Screen.height, cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
        float x0 = (Mathf.Min(a.x, c.x) - cx) * s, x1 = (Mathf.Max(a.x, c.x) - cx) * s, y0 = (Mathf.Min(a.y, c.y) - cy) * s, y1 = (Mathf.Max(a.y, c.y) - cy) * s;
        return x0 < right + sideGap && x1 > left - sideGap && y1 > top - height - DodgeGap && y0 < top + DodgeGap ? y0 - DodgeGap : top;
    }

    private static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        var p = new Vector2(x, y);
        if (rect.anchoredPosition != p) rect.anchoredPosition = p;
        var s = new Vector2(w, h);
        if (rect.sizeDelta != s) rect.sizeDelta = s;
    }

    private static void Ink(TextMeshProUGUI text, Color c) => AvBind.Color(text, new Color(c.r, c.g, c.b, 1f));

    private string detailText = "";

    private void WriteDetail(AlertKind kind)
    {
        int also = -1;
        for (int k = 0; k < AlertBoard.Count && also < 0; k++)
            if (k != (int)kind && AlertBoard.IsWarning((AlertKind)k) && board.IsUp((AlertKind)k)) also = k;
        bool warning = AlertBoard.IsWarning(kind), locked = warning && board.IsUp(AlertKind.Locked), bingo = warning && board.IsUp(AlertKind.Bingo);
        int n = AlertText.Detail(buf, kind, inputs);
        string order = kind == AlertKind.Missile ? AlertText.CallWord(AlertText.MissileCall(inputs.Seeker, inputs.MissileTtiS)) : kind == AlertKind.Bingo ? MfdStrings.Hud.Rtb : "";
        int key = (int)kind * 7919 + n * 131 + also + order.Length * 17 + (locked ? 1009 : 0) + (bingo ? 2003 : 0);
        for (int i = 0; i < n; i++) key = key * 31 + buf[i];
        if (key == detailKey) return;
        detailKey = key;
        string text = Join(also < 0 ? "" : AlertText.Word((AlertKind)also), new string(buf, 0, n));
        if (locked) text = Join(text, MfdStrings.Hud.Locked);
        if (bingo) text = Join(text, MfdStrings.Hud.Bingo);
        detailText = text;
        if (call.text != order)
        {
            call.text = order;
            callW = order.Length > 0 ? call.GetPreferredValues(order).x : 0f;
        }
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + " · " + b;

    public void PaintRing(Aircraft aircraft, ThreatWatch threats, float now, in HudView view)
    {
        if (ring == null || !ring.gameObject.activeSelf || aircraft == null || !IsCockpitFirstPerson()) return;
        float k = view.CanvasSize.y / 1080f;
        if (!view.Valid || !(k > 0.01f)) return;
        float w = view.CanvasSize.x / k, h = 1080f;
        HudTokens t = VanillaHudStyle.Tokens;
        AvQuadBuffer b = ringLines.Buffer;
        b.Clear();
        ringPool.BeginFrame();
        float rx = ThreatRing.WidthShare * w, ry = ThreatRing.HeightShare * h;
        Vector3 ownPos = aircraft.transform.position, ownVelocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        int n = threats.LiveMissiles(missiles, numbers), used = 0, taken = 0, placed = 0;
        for (int i = 0; i < n; i++)
        {
            Vector3 rel = missiles[i].transform.position - ownPos, velocity = missiles[i].rb != null ? missiles[i].rb.linearVelocity : Vector3.zero;
            float range = rel.magnitude;
            ttis[i] = ThreatWatch.Tti(range, range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN, velocity.magnitude);
        }
        // Soonest first, so a missile inside the ellipse (the AR diamond's) never costs one of the three chevrons.
        while (used < RingMax)
        {
            int i = -1;
            for (int j = 0; j < n; j++) if ((taken >> j & 1) == 0 && (i < 0 || ttis[j] < ttis[i])) i = j;
            if (i < 0) break;
            taken |= 1 << i;
            if (!Mark(view, k, missiles[i].transform.position, w, h, rx, ry, ref missileSides[i], out float angle)) continue;
            float size = ThreatRing.Size(ttis[i]), rad = angle * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad), r = ThreatRing.Reach(angle, rx, ry) + size * 0.5f;
            HudKey.Chevron(b, cos * r, sin * r, size, angle, HudStroke.Heavy, t.WarningRgba);
            // Default keeps the inner echo chevron.
            if (HudLooks.Default) AvStrokes.Chevron(b, cos * (r - size * 0.6f), sin * (r - size * 0.6f), size * 0.75f, angle, HudStroke.Hairline, t.WarningRgba.WithAlpha(0.55f));
            // Default names chevrons only when there are several to tell apart: one missile's countdown is the banner's.
            if (HudLooks.Default && n > 1) RingLabel(i, cos * r, sin * r, size, cos >= 0f, ref placed, t.Warning);
            used++;
        }
        ringPool.EndFrame();
        System.Array.Clear(missiles, 0, missiles.Length);
        if (used < RingMax && threats.TryLock(now, out Unit emitter, out _) && Mark(view, k, emitter.transform.position, w, h, rx, ry, ref lockSide, out float lockAngle))
        {
            float rad = lockAngle * Mathf.Deg2Rad, r = ThreatRing.Reach(lockAngle, rx, ry) + 8f;
            HudKey.Diamond(b, Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 7f, HudStroke.Heavy, t.CautionRgba);
        }

        PaintPullUpBreakX(b, aircraft, view, k, w, h, t.WarningRgba);
        ringLines.Commit();
    }

    // Default labels each chevron beside it, on its outer side, as "M1 12S".
    private void RingLabel(int i, float x, float y, float size, bool right, ref int placed, Color ink)
    {
        RingSlot slot = ringPool.Rent();
        if (slot is null) return;
        TextMeshProUGUI label = slot.Text;
        int n = AvNumFormat.Append(ringBuf, 0, "M");
        n = AvNumFormat.Write(ringBuf, n, numbers[i], 0);
        n = AvNumFormat.Append(ringBuf, n, " ");
        n = AvNumFormat.Write(ringBuf, n, float.IsFinite(ttis[i]) ? Mathf.Clamp(Mathf.CeilToInt(ttis[i]), 0, 999) : 0, 0);
        n = AvNumFormat.Append(ringBuf, n, "S");
        if (AvBind.Chars(label, ringBuf, n, ref slot.Key)) slot.W = label.GetPreferredValues().x;
        float x0 = right ? x + size * 0.5f + 6f : x - size * 0.5f - 6f - slot.W, x1 = x0 + slot.W;
        float ly = ThreatRing.Stack(x0, x1, y, TopCentre.ValuePt + LabelGap, labelX0, labelX1, labelY, placed);
        labelX0[placed] = x0;
        labelX1[placed] = x1;
        labelY[placed++] = ly;
        RectTransform rect = label.rectTransform;
        var pivot = new Vector2(right ? 0f : 1f, 0.5f);
        if (rect.pivot != pivot) rect.pivot = pivot;
        TextAlignmentOptions align = right ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
        if (label.alignment != align) label.alignment = align;
        var at = new Vector2(right ? x0 : x1, ly);
        if (rect.anchoredPosition != at) rect.anchoredPosition = at;
        Ink(label, ink);
    }

    private void PaintPullUpBreakX(AvQuadBuffer b, Aircraft aircraft, in HudView view, float k, float w, float h, Rgba ink)
    {
        if (!on || !board.IsUp(AlertKind.PullUp)) return;
        float cx = 0f, cy = 0f;
        Vector3 boresightWorld = aircraft.transform.position + aircraft.transform.forward * 4000f;
        if (view.Project(boresightWorld, out Vector2 proj))
            HudCues.ClampBreakXCenter(proj.x / k, proj.y / k, w * 0.28f, h * 0.25f, out cx, out cy);

        BreakXGeometry bx = ArHmdDomain.ComputeBreakX(cx, cy, BreakXHalfSpan, BreakXCenterGap);
        for (int i = 0; i < 4; i++)
        {
            bx.GetArm(i, out float x0, out float y0, out float x1, out float y1);
            HudKey.Line(b, x0, y0, x1, y1, 3f, ink);
        }
    }

    private static bool Mark(in HudView view, float k, Vector3 world, float w, float h, float rx, float ry, ref int prevSide, out float angle)
    {
        Vector3 local = view.Cam.transform.InverseTransformPoint(world);
        float sx = 0f, sy = 0f;
        if (local.z > 0f && view.Project(world, out Vector2 c))
        {
            sx = c.x / k;
            sy = c.y / k;
            prevSide = local.x >= 0f ? 1 : -1;
            return ThreatRing.Place(local.x, local.y, local.z, sx, sy, rx, ry, w * 0.5f, h * 0.5f, out angle);
        }

        if (local.z <= 0f)
        {
            int side = ArHmdDomain.RearHysteresisSide(local.x, local.z, prevSide);
            prevSide = side;
            float horiz = Mathf.Sqrt(local.x * local.x + local.z * local.z);
            float dx = side * horiz;
            angle = Mathf.Abs(dx) < 1e-6f && Mathf.Abs(local.y) < 1e-6f
                ? (side > 0 ? 0f : 180f)
                : Mathf.Atan2(local.y, dx) * Mathf.Rad2Deg;
            return true;
        }

        prevSide = local.x >= 0f ? 1 : -1;
        return ThreatRing.Place(local.x, local.y, local.z, local.x, local.y, rx, ry, w * 0.5f, h * 0.5f, out angle);
    }

    private void PaintCallout(float now, in HudTokens t)
    {
        ShotCallouts c = CueFeed.Callouts;
        // Kills belong to the game's KillDisplay.
        bool live = c.Live(now) && c.Kind != CalloutKind.Destroyed;
        if (callout.gameObject.activeSelf != live) callout.gameObject.SetActive(live);
        if (!live) return;
        if (c.Version != calloutVersion || HudLooks.Version != calloutLook)
        {
            calloutVersion = c.Version;
            calloutLook = HudLooks.Version;
            float pt = TopCentre.NamePt;
            string text = ShotCallouts.Word(c.Kind);
            calloutWord.text = text;
            AvIcons.Set(calloutIcon, ShotCallouts.Icon(c.Kind), pt);
            Color tone = c.Kind == CalloutKind.Hit ? t.Hi : t.Dim;
            calloutWord.color = tone;
            calloutIcon.color = tone;
            float textWidth = calloutWord.GetPreferredValues(text).x, block = pt + IconGap + textWidth, half = block * 0.5f + TopCentre.Pad;
            calloutIcon.rectTransform.anchoredPosition = new Vector2(-block * 0.5f + pt * 0.5f, 0f);
            calloutWord.rectTransform.anchoredPosition = new Vector2(block * 0.5f - textWidth * 0.5f, 0f);
            AvQuadBuffer b = calloutLines.Buffer;
            b.Clear();
            HudPlate.Fill(b, -half, -BoxHalfH, half, BoxHalfH, HudPlate.Navy);
            calloutLines.Commit();
        }
        float age = now - c.At, s = AvMotion.ReducedMotion ? 1f : ShotCallouts.Scale(age);
        callout.anchoredPosition = new Vector2(0f, -CalloutDown);
        callout.localScale = new Vector3(s, s, 1f);
        calloutGroup.alpha = ShotCallouts.Alpha(age);
    }

    private void WatchShots(float now)
    {
        ShotLedger ledger = ShotFeed.Ledger;
        if (ledger.Version == ledgerVersion) return;
        ledgerVersion = ledger.Version;
        float newest = lastCalled;
        for (int i = 0; i < ShotLedger.Capacity; i++)
        {
            CalloutKind kind = ShotCallouts.Of(ledger.State(i));
            float at = ledger.Time(i);
            if (kind == CalloutKind.None || !(at > lastCalled) || at > now + 1f) continue;
            CueFeed.Callouts.Push(kind, ledger.Name(i), at);
            if (at > newest) newest = at;
        }
        lastCalled = newest;
    }

    private static TMP_Text Icon(RectTransform parent, float size)
    {
        TMP_Text icon = AvIcons.Make(parent, AvIcon.None, size, Color.white);
        RectTransform rect = icon.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(size * 1.4f, size * 1.4f);
        return icon;
    }

    private TextMeshProUGUI Text(RectTransform parent, string name, float size, float spacing, bool bold = false)
    {
        TextMeshProUGUI text = HudText.Make(parent, name, font, fontMaterial, TextAlignmentOptions.Center, size);
        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(640f, size * 1.5f);
        text.characterSpacing = spacing;
        text.richText = false;
        if (bold) text.fontStyle |= FontStyles.Bold;
        return text;
    }

    private TextMeshProUGUI Word(RectTransform parent, string name, float size, bool bold, float pivotX, float spacing = 0f)
    {
        TextMeshProUGUI text = Text(parent, name, size, spacing, bold);
        text.alignment = pivotX > 0.5f ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        text.rectTransform.pivot = new Vector2(pivotX, 0.5f);
        text.rectTransform.sizeDelta = new Vector2(size * 12f, size * 1.5f);
        return text;
    }

    public void Hide()
    {
        on = false;
        LaneBox = default;
        TopCentre.LineUp = TopCentre.WarningUp = false;
        board.Reset();
        if (root != null) root.gameObject.SetActive(false);
        if (ring != null) ring.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        if (ring != null) Object.Destroy(ring.gameObject);
        root = ring = null;
        canvasRoot = null;
        on = false;
        LaneBox = default;
        TopCentre.LineUp = TopCentre.WarningUp = false;
        board.Reset();
        CueFeed.Callouts.Clear();
    }
}
