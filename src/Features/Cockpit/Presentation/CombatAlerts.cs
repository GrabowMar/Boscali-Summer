using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed class CombatAlerts
{
    private const int RingMax = 6;

    internal const float CalloutDown = 120f;

    private const float BaselineDrop = 0.25f;
    private const float IconGap = 8f, WordSpacing = 10f, LineSpacing = 2f;
    private const float BreakXHalfSpan = 96f, BreakXCenterGap = 20f;
    private const float JhmcsInnerRadius = 42f, JhmcsTargetGap = 16f;

    private RectTransform canvasRoot, root, ring, line, callout;
    private TMP_FontAsset font;
    private Material fontMaterial;
    private TextMeshProUGUI kindWord, middle, call, calloutWord, calloutSub;
    private TMP_Text calloutIcon;

    private float kindW, middleW, callW, stickyContent;
    private sealed class RingSlot
    {
        public TextMeshProUGUI Text;
        public int Key = int.MinValue;
    }

    private string middleShown = "";
    private AvPool<RingSlot> ringPool;
    private CanvasGroup calloutGroup, nativeList;
    private AvVector lineLines, ringLines, calloutLines;
    private float lastK;

    private readonly AlertBoard board = new AlertBoard();
    private AlertInputs inputs;
    private readonly char[] buf = new char[96], ringBuf = new char[24];
    private bool on;
    private int kindKey = -1, detailKey, calloutVersion = -1, ledgerVersion = -1;
    private float lastCalled = float.PositiveInfinity;

    private TextMeshProUGUI jamWord;
    private bool jam;

    private readonly Missile[] missiles = new Missile[RingMax];
    private readonly int[] numbers = new int[RingMax];
    private readonly int[] missileSides = new int[RingMax];
    private int lockSide, jhmcsSide;

    internal bool Shown => root != null && root.gameObject.activeSelf;
    internal bool WarningUp => on && (board.IsUp(AlertKind.PullUp) || board.IsUp(AlertKind.Missile) || board.IsUp(AlertKind.Fire) || board.IsUp(AlertKind.EngineOut) || board.IsUp(AlertKind.Locked));

    public void SetJam(bool up) => jam = up;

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
        ringLines = AvVector.Create(ring, "Ring", 256, HudGlow.Stroke, HudGlow.Alpha);
        ringPool = new AvPool<RingSlot>(() =>
        {
            TextMeshProUGUI label = Text(ring, "RingLabel", TopCentre.ValuePt, LineSpacing, bold: true);
            label.rectTransform.sizeDelta = new Vector2(112f, TopCentre.ValuePt * 1.5f);
            return new RingSlot { Text = label };
        }, (s, active) => AvBind.Active(s.Text, active), initialCapacity: RingMax, maxCapacity: RingMax);
        ringPool.BeginFrame();
        for (int i = 0; i < RingMax; i++) ringPool.Rent();
        ringPool.BeginFrame();
        ringPool.EndFrame();

        line = HudUi.CenterHolder(root, "Line");
        lineLines = AvVector.Create(line, "Lines", 16, HudGlow.Stroke, HudGlow.Alpha);
        kindWord = Word(line, "Kind", TopCentre.ValuePt, HudStep.Value, 0f);
        middle = Word(line, "Detail", TopCentre.DetailPt, HudStep.Body, 0f);
        middle.overflowMode = TextOverflowModes.Ellipsis;
        call = Word(line, "Call", TopCentre.ValuePt, HudStep.Value, 1f);

        callout = HudUi.CenterHolder(root, "Callout");
        calloutGroup = HudUi.QuietGroup(callout.gameObject);
        calloutLines = AvVector.Create(callout, "Lines", 16, HudGlow.Stroke, HudGlow.Alpha);
        calloutWord = Text(callout, "Word", TopCentre.NamePt, WordSpacing, bold: true);
        calloutIcon = Icon(callout, TopCentre.NamePt);
        calloutSub = Text(callout, "Sub", TopCentre.LabelPt, LineSpacing);
        calloutSub.rectTransform.anchoredPosition = new Vector2(0f, -TopCentre.NamePt * 0.7f - TopCentre.LabelPt);

        jamWord = Word(root, "Jam", TopCentre.LabelPt, HudStep.Label, 0f);
        jamWord.text = JamText;
        jamWord.gameObject.SetActive(false);

        line.gameObject.SetActive(false);
        callout.gameObject.SetActive(false);
        root.gameObject.SetActive(false);
        ring.gameObject.SetActive(false);
        lastK = 0f;
        kindKey = calloutVersion = -1;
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
        float radarAlt = aircraft.radarAlt, climb = aircraft.rb != null ? aircraft.rb.velocity.y : 0f;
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
        if (!show)
        {
            TopCentre.LineUp = false;
            NativeList(false);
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
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        PaintLine(now, 1080f, boardBox, palette);
        PaintCallout(now, palette);
        NativeList(true);
    }
    private const string JamText = "EW JAM";

    private static float Shift(HudBoard boardBox, float width, float height) =>
        boardBox != null && boardBox.TryGetScreenBox(out float l, out float t, out float r, out float bt)
            ? TopCentre.LaneShift(Screen.width, Screen.height, width, TopCentre.LineTop - TopCentre.Lift, height, l, t, r, bt) : 0f;

    private void PaintLine(float now, float h, HudBoard boardBox, VanillaHudStyle.Palette palette)
    {
        bool up = board.Banner(now, out AlertKind kind);
        if (line.gameObject.activeSelf != up) line.gameObject.SetActive(up);
        TopCentre.LineUp = up;
        float top = h * 0.5f - TopCentre.LineTop + TopCentre.Lift, rowY = top - TopCentre.LineHeight * 0.5f + 2f;
        bool jamShown = !up && !TopCentre.CardUp && jam;
        if (jamWord.gameObject.activeSelf != jamShown) jamWord.gameObject.SetActive(jamShown);
        if (jamShown)
        {
            float sx = Shift(boardBox, TopCentre.Width, TopCentre.CardHeight);
            jamWord.rectTransform.anchoredPosition = new Vector2(sx - TopCentre.Width * 0.5f, rowY);
            Ink(jamWord, palette.Warning);
        }
        if (!up) { kindKey = -1; return; }

        if ((int)kind != kindKey)
        {
            kindKey = (int)kind;
            kindWord.text = AlertText.Word(kind);
            kindW = kindWord.GetPreferredValues(kindWord.text).x;
            stickyContent = 0f;
            detailKey = 0;
            WriteDetail(kind);
        }
        bool warning = AlertBoard.IsWarning(kind);
        Color tone = warning ? palette.Alert : palette.Warning;
        string wanted = detailText;
        if (middleShown != wanted)
        {
            middleShown = wanted;
            middle.text = wanted;
            middleW = wanted.Length > 0 ? middle.GetPreferredValues(wanted).x : 0f;
        }
        float content = kindW + (middleW > 0f ? TopCentre.WordGap + middleW : 0f) + (callW > 0f ? TopCentre.CallGap + callW : 0f);
        if (content > stickyContent) stickyContent = content;
        float boxW = TopCentre.BoxWidth(stickyContent), x = Shift(boardBox, boxW, TopCentre.LineHeight);
        float left = x - boxW * 0.5f, right = x + boxW * 0.5f, bottom = top - TopCentre.LineHeight, room = Mathf.Max(0f, TopCentre.MiddleRoom(boxW, kindW, callW));
        Place(kindWord.rectTransform, left + TopCentre.Pad, rowY, kindW + 8f, TopCentre.ValuePt * 1.5f);

        Place(middle.rectTransform, left + TopCentre.Pad + kindW + TopCentre.WordGap, rowY - (TopCentre.ValuePt - TopCentre.DetailPt) * BaselineDrop, Mathf.Min(middleW + 8f, room), TopCentre.DetailPt * 1.5f);
        Place(call.rectTransform, right - TopCentre.Pad, rowY, callW + 8f, TopCentre.ValuePt * 1.5f);
        bool calm = AvMotion.ReducedMotion;
        InkRgb(kindWord, tone);
        AvBind.Alpha(kindWord, calm || AlertText.Lit(kind, now - board.Since(kind), inputs.MissileTtiS) ? 1f : 0.15f);
        Ink(middle, VanillaHudStyle.Ink);
        Ink(call, VanillaHudStyle.InkHi);

        AvQuadBuffer b = lineLines.Buffer;
        b.Clear();
        Rgba ink = tone.ToRgba();

        float share = AlertText.Countdown(kind, inputs);
        if (!float.IsNaN(share))
        {
            float run = boxW - TopCentre.Pad * 2f, fuseY = bottom + 4f;
            AvStrokes.Fill(b, left + TopCentre.Pad, fuseY - 0.5f, run, 1f, ink.WithAlpha(HudInk.LineLow));
            AvStrokes.Fill(b, left + TopCentre.Pad, fuseY - 0.5f, run * share, 1f, ink);
        }
        lineLines.Commit();
    }

    private static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        var p = new Vector2(x, y);
        if (rect.anchoredPosition != p) rect.anchoredPosition = p;
        var s = new Vector2(w, h);
        if (rect.sizeDelta != s) rect.sizeDelta = s;
    }

    private static void InkRgb(TextMeshProUGUI text, Color c) => AvBind.ColorRgb(text, c);

    private static void Ink(TextMeshProUGUI text, Color c) => AvBind.Color(text, new Color(c.r, c.g, c.b, 1f));

    private string detailText = "";

    private void WriteDetail(AlertKind kind)
    {
        int also = -1;
        for (int k = 0; k < AlertBoard.Count && also < 0; k++)
            if (k != (int)kind && AlertBoard.IsWarning((AlertKind)k) && board.IsUp((AlertKind)k)) also = k;
        int n = AlertText.Detail(buf, kind, inputs);
        string order = kind == AlertKind.Missile ? AlertText.CallWord(AlertText.MissileCall(inputs.Seeker, inputs.MissileTtiS)) : kind == AlertKind.Bingo ? "RTB" : "";
        int key = (int)kind * 7919 + n * 131 + also + order.Length * 17;
        for (int i = 0; i < n; i++) key = key * 31 + buf[i];
        if (key == detailKey) return;
        detailKey = key;
        string text = new string(buf, 0, n);
        detailText = also < 0 ? text : AlertText.Word((AlertKind)also) + (n > 0 ? " · " + text : "");
        if (call.text != order)
        {
            call.text = order;
            callW = order.Length > 0 ? call.GetPreferredValues(order).x : 0f;
        }
    }

    public void PaintRing(Aircraft aircraft, ThreatWatch threats, float now, in HudView view)
    {
        if (ring == null || !ring.gameObject.activeSelf || aircraft == null || !IsCockpitFirstPerson()) return;
        float k = view.CanvasSize.y / 1080f;
        if (!view.Valid || !(k > 0.01f)) return;
        float w = view.CanvasSize.x / k, h = 1080f;
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        AvQuadBuffer b = ringLines.Buffer;
        b.Clear();
        int used = 0;
        ringPool.BeginFrame();
        bool calm = AvMotion.ReducedMotion;
        float rx = ThreatRing.WidthShare * w, ry = ThreatRing.HeightShare * h;
        Vector3 ownPos = aircraft.transform.position, ownVelocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
        int n = threats.LiveMissiles(missiles, numbers);
        for (int i = 0; i < n && used < RingMax; i++)
        {
            Vector3 pos = missiles[i].transform.position, rel = pos - ownPos;
            Vector3 velocity = missiles[i].rb != null ? missiles[i].rb.velocity : Vector3.zero;
            float range = rel.magnitude, closure = range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN;
            float tti = ThreatWatch.Tti(range, closure, velocity.magnitude);
            if (!Mark(view, k, pos, w, h, rx, ry, ref missileSides[i], out float angle)) continue;
            float size = ThreatRing.Size(tti);
            Rgba c = palette.Alert.ToRgba().WithAlpha(calm || ThreatRing.Lit(tti, now) ? 1f : 0.25f);
            float rad = angle * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad), r = ThreatRing.Reach(angle, rx, ry) + size * 0.5f;

            AvStrokes.Chevron(b, cos * r, sin * r, size, angle, HudStroke.Standard, c);
            AvStrokes.Chevron(b, cos * (r - size * 0.6f), sin * (r - size * 0.6f), size * 0.75f, angle, HudStroke.Hairline, c.WithAlpha(c.A * 0.55f));
            int seconds = float.IsFinite(tti) ? Mathf.Clamp(Mathf.CeilToInt(tti), 0, 999) : 0;

            bool inward = sin > 0.6f || sin < -0.6f;
            used++;
            RingLabel(cos, sin, inward ? r - size * 1.1f - 4f : r + size * 0.5f + 6f, numbers[i] * 1000 + seconds, numbers[i], seconds, c, inward);
        }
        System.Array.Clear(missiles, 0, missiles.Length);
        if (used < RingMax && threats.TryLock(now, out Unit emitter, out _) && Mark(view, k, emitter.transform.position, w, h, rx, ry, ref lockSide, out float lockAngle))
        {
            Rgba c = palette.Warning.ToRgba();
            float rad = lockAngle * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad), r = ThreatRing.Reach(lockAngle, rx, ry) + 8f;
            AvStrokes.Diamond(b, cos * r, sin * r, 7f, HudStroke.Standard, c);
        }

        PaintPullUpBreakX(b, aircraft, view, k, w, h, now, calm, palette);
        PaintJhmcsTargetLocator(b, aircraft, view, k, w, h, palette);

        ringPool.EndFrame();
        ringLines.Commit();
    }

    private void PaintPullUpBreakX(AvQuadBuffer b, Aircraft aircraft, in HudView view, float k, float w, float h, float now, bool calm, in VanillaHudStyle.Palette palette)
    {
        if (!on || !board.IsUp(AlertKind.PullUp)) return;
        float age = now - board.Since(AlertKind.PullUp);
        float alpha = calm || AlertText.Lit(AlertKind.PullUp, age, inputs.GroundS) ? 0.95f : 0.25f;
        Rgba alertInk = palette.Alert.ToRgba().WithAlpha(alpha);

        float cx = 0f, cy = 0f;
        Vector3 boresightWorld = aircraft.transform.position + aircraft.transform.forward * 4000f;
        if (view.Project(boresightWorld, out Vector2 proj))
            HudCues.ClampBreakXCenter(proj.x / k, proj.y / k, w * 0.28f, h * 0.25f, out cx, out cy);

        BreakXGeometry bx = ArHmdDomain.ComputeBreakX(cx, cy, BreakXHalfSpan, BreakXCenterGap);
        for (int i = 0; i < 4; i++)
        {
            bx.GetArm(i, out float x0, out float y0, out float x1, out float y1);
            AvStrokes.Line(b, x0, y0, x1, y1, HudStroke.Heavy, alertInk);
        }
    }

    private void PaintJhmcsTargetLocator(AvQuadBuffer b, Aircraft aircraft, in HudView view, float k, float w, float h, in VanillaHudStyle.Palette palette)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        List<Unit> targets = hud != null ? hud.GetTargetList() : null;
        if (targets == null || targets.Count == 0) return;
        Unit primary = targets[0];
        if (primary == null || primary.disabled) return;

        Vector3 targetWorld = primary.transform.position;
        if (hud.TryGetMarker(primary, out HUDUnitMarker marker) && marker != null && marker.outdated &&
            aircraft.NetworkHQ != null && aircraft.NetworkHQ.TryGetKnownPosition(primary, out GlobalPosition known))
        {
            targetWorld = known.ToLocalPosition();
        }

        Vector3 local = view.Cam.transform.InverseTransformPoint(targetWorld);
        float offBoresight = ArHmdDomain.OffBoresightDeg(local.x, local.y, local.z);
        if (offBoresight <= ArHmdDomain.JhmcsLocatorMinDeg) return;

        Vector2 proj = default;
        bool hasProj = local.z > 0f && view.Project(targetWorld, out proj);
        EllipseClampResult clamp = ArHmdDomain.ClampToEllipse(
            local.x, local.y, local.z,
            hasProj, hasProj ? proj.x / k : 0f, hasProj ? proj.y / k : 0f,
            w, h, jhmcsSide);
        jhmcsSide = clamp.Side;

        Rgba jhmcsInk = palette.AllClear.ToRgba().WithAlpha(0.85f);
        if (ArHmdDomain.TryTargetLocatorLine(offBoresight, clamp.X, clamp.Y, JhmcsInnerRadius, JhmcsTargetGap, out float x0, out float y0, out float x1, out float y1))
            AvStrokes.DashedLine(b, x0, y0, x1, y1, 10f, 6f, HudStroke.Standard, jhmcsInk);

        if (!clamp.OnScreen)
            AvStrokes.Chevron(b, clamp.X, clamp.Y, 9f, clamp.AngleDeg, HudStroke.Standard, jhmcsInk);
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

    private void RingLabel(float cos, float sin, float r, int key, int number, int seconds, Rgba c, bool inward = false)
    {
        RingSlot slot = ringPool.Rent();
        if (slot == null) return;
        TextMeshProUGUI label = slot.Text;
        if (slot.Key != key)
        {
            slot.Key = key;
            int n = AvNumFormat.Append(ringBuf, 0, "M");
            n = AvNumFormat.Write(ringBuf, n, number, 0);
            n = AvNumFormat.Append(ringBuf, n, " ");
            n = AvNumFormat.Write(ringBuf, n, seconds, 0);
            n = AvNumFormat.Append(ringBuf, n, "S");
            label.SetText(ringBuf, 0, n);
        }
        RectTransform rect = label.rectTransform;
        float px = inward ? -cos : cos, py = inward ? -sin : sin;

        var pivot = new Vector2(px > 0.35f ? 0f : px < -0.35f ? 1f : 0.5f, 0.5f - 0.5f * py);
        if (rect.pivot != pivot) rect.pivot = pivot;
        TextAlignmentOptions align = px > 0.35f ? TextAlignmentOptions.MidlineLeft : px < -0.35f ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center;
        if (label.alignment != align) label.alignment = align;
        var at = new Vector2(cos * r, sin * r);
        if (rect.anchoredPosition != at) rect.anchoredPosition = at;
        AvBind.Color(label, new Color(c.R, c.G, c.B, c.A));
    }

    private void PaintCallout(float now, VanillaHudStyle.Palette palette)
    {
        ShotCallouts c = CueFeed.Callouts;
        bool live = c.Live(now);
        if (callout.gameObject.activeSelf != live) callout.gameObject.SetActive(live);
        if (!live) return;
        if (c.Version != calloutVersion)
        {
            calloutVersion = c.Version;
            string text = ShotCallouts.Word(c.Kind) + (c.Streak > 1 ? " x" + c.Streak : "");
            calloutWord.text = text;
            AvIcons.Set(calloutIcon, ShotCallouts.Icon(c.Kind), TopCentre.NamePt);
            bool sub = c.Kind == CalloutKind.Destroyed && !string.IsNullOrEmpty(c.Sub);
            calloutSub.gameObject.SetActive(sub);
            if (sub) calloutSub.text = c.Sub;
            Color ink = palette.AllClear;
            Color tone = c.Kind == CalloutKind.Destroyed || c.Kind == CalloutKind.Hit ? VanillaHudStyle.InkHi : c.Kind == CalloutKind.Decoyed ? palette.Warning
                : c.Kind == CalloutKind.Missed ? VanillaHudStyle.InkDim : ink;
            calloutWord.color = tone;
            calloutIcon.color = tone;
            calloutSub.color = new Color(ink.r, ink.g, ink.b, 1f);
            float textWidth = calloutWord.GetPreferredValues(text).x, block = TopCentre.NamePt + IconGap + textWidth;
            calloutIcon.rectTransform.anchoredPosition = new Vector2(-block * 0.5f + TopCentre.NamePt * 0.5f, 0f);
            calloutWord.rectTransform.anchoredPosition = new Vector2(block * 0.5f - textWidth * 0.5f, 0f);
            float half = block * 0.5f + TopCentre.Arm * 2f;
            AvQuadBuffer b = calloutLines.Buffer;
            b.Clear();
            Rgba line = tone.ToRgba();

            if (c.Kind == CalloutKind.Destroyed)
            {
                AvStrokes.Line(b, -half - 34f, 0f, -half - 6f, 0f, HudStroke.Hairline, line);
                AvStrokes.Line(b, half + 6f, 0f, half + 34f, 0f, HudStroke.Hairline, line);
            }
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

    private void NativeList(bool hide)
    {
        if (nativeList == null)
        {
            if (!hide) return;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            ThreatList list = hud != null ? hud.threatList : null;
            if (list == null || (nativeList = list.gameObject.AddComponent<CanvasGroup>()) == null) return;
            nativeList.blocksRaycasts = false;
        }
        float alpha = hide ? 0f : 1f;
        if (nativeList.alpha != alpha) nativeList.alpha = alpha;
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

    private TextMeshProUGUI Word(RectTransform parent, string name, float size, HudStep step, float pivotX)
    {
        TextMeshProUGUI text = Text(parent, name, size, HudType.Tracking(step), HudType.Bold(step, warning: name == "Jam"));
        text.alignment = pivotX > 0.5f ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        text.rectTransform.pivot = new Vector2(pivotX, 0.5f);
        text.rectTransform.sizeDelta = new Vector2(size * 12f, size * 1.5f);
        return text;
    }

    public void Hide()
    {
        on = false;
        TopCentre.LineUp = false;
        board.Reset();
        NativeList(false);
        if (root != null) root.gameObject.SetActive(false);
        if (ring != null) ring.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (nativeList != null) Object.Destroy(nativeList);
        nativeList = null;
        if (root != null) Object.Destroy(root.gameObject);
        if (ring != null) Object.Destroy(ring.gameObject);
        root = ring = null;
        canvasRoot = null;
        on = false;
        board.Reset();
        CueFeed.Callouts.Clear();
    }
}
