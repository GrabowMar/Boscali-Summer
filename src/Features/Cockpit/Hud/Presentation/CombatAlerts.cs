using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Patches;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed class CombatAlerts
    {
        private const int RingMax = 6;

        internal const float CalloutDown = 120f;

        private const float Flank = 40f, BaselineDrop = 0.25f;

        private const float IconGap = 8f, EdgeDepth = 90f, WordSpacing = 10f, LineSpacing = 2f;
        private static readonly AccessTools.FieldRef<CombatHUD, ThreatList> ThreatListRef = FieldRefs.OrNull<CombatHUD, ThreatList>("threatList");

        private RectTransform canvasRoot, root, ring, line, callout;

        internal Transform Root => root;
        private TMP_FontAsset font;
        private Material fontMaterial;
        private TextMeshProUGUI kindWord, middle, call, calloutWord, calloutSub;
        private TMP_Text calloutIcon;

        private float kindW, middleW, callW, stickyContent;
        private string middleShown = "";
        private readonly TextMeshProUGUI[] ringLabels = new TextMeshProUGUI[RingMax];
        private readonly int[] ringKeys = new int[RingMax];
        private CanvasGroup calloutGroup, nativeList;
        private AvVector edgeLines, lineLines, ringLines, calloutLines;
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

        internal bool Shown => root != null && root.gameObject.activeSelf;
        internal bool TerrainAlert => on && board.IsUp(AlertKind.PullUp);

        internal bool WarningUp => on && (board.IsUp(AlertKind.PullUp) || board.IsUp(AlertKind.Missile) || board.IsUp(AlertKind.Fire) || board.IsUp(AlertKind.EngineOut) || board.IsUp(AlertKind.Locked));
        internal string LineWord => line != null && line.gameObject.activeSelf ? kindWord.text : "";
        internal string DetailText => line != null && line.gameObject.activeSelf ? middle.text : "";
        internal string CallText => line != null && line.gameObject.activeSelf ? call.text : "";
        internal bool JamShown => jamWord != null && jamWord.gameObject.activeSelf;

        public void SetJam(bool up) => jam = up;
        internal int RingMarks { get; private set; }
        internal string CalloutText => callout != null && callout.gameObject.activeSelf ? calloutWord.text : "";
        internal bool NativeListHidden => nativeList != null && nativeList.alpha == 0f;

        public bool Ensure()
        {
            if (root != null && ring != null && canvasRoot != null) return true;
            if (root != null) Object.Destroy(root.gameObject);
            if (ring != null) Object.Destroy(ring.gameObject);
            root = ring = null;
            if (!HudLayer.Ensure()) return false;
            canvasRoot = (RectTransform)HudLayer.HudCanvas.transform;
            VanillaHudStyle.TryHudFont(out font, out fontMaterial);

            root = Holder(HudLayer.Data, "BoscaliCombatAlerts");

            ring = Holder(HudLayer.Motion, "BoscaliThreatRing");
            edgeLines = AvVector.Create(ring, "EdgeGlow", 32);
            ringLines = AvVector.Create(ring, "Ring", 160, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            for (int i = 0; i < RingMax; i++)
            {
                ringLabels[i] = Text(ring, "RingLabel", TopCentre.ValuePt, LineSpacing, bold: true);
                ringLabels[i].rectTransform.sizeDelta = new Vector2(112f, TopCentre.ValuePt * 1.5f);
                ringLabels[i].gameObject.SetActive(false);
                ringKeys[i] = int.MinValue;
            }

            line = Holder(root, "Line");
            lineLines = AvVector.Create(line, "Lines", 16, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            kindWord = Word(line, "Kind", TopCentre.ValuePt, HudStep.Value, 0f);
            middle = Word(line, "Detail", TopCentre.DetailPt, HudStep.Body, 0f);
            middle.overflowMode = TextOverflowModes.Ellipsis;
            call = Word(line, "Call", TopCentre.ValuePt, HudStep.Value, 1f);

            callout = Holder(root, "Callout");
            calloutGroup = callout.gameObject.AddComponent<CanvasGroup>();
            calloutGroup.blocksRaycasts = false;
            calloutGroup.interactable = false;
            calloutLines = AvVector.Create(callout, "Lines", 16, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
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
            VisorGlitch.Attach(root);
            VisorGlitch.Attach(ring);
            VisorGlitch.Rescan();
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

        public void Frame(Aircraft aircraft, IHudBoard boardBox, float now)
        {
            if (root == null) return;
            bool show = on && aircraft != null;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (ring.gameObject.activeSelf != show) ring.gameObject.SetActive(show);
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
                root.localScale = ring.localScale = new Vector3(k, k, 1f);
                lastK = k;
            }
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            PaintLine(now, 1080f, boardBox, palette);
            PaintCallout(now, palette);
            NativeList(true);
        }
        private const string JamText = "EW JAM";

        private static float Shift(IHudBoard boardBox, float width, float height) =>
            boardBox != null && boardBox.TryGetScreenBox(out float l, out float t, out float r, out float bt)
                ? TopCentre.LaneShift(Screen.width, Screen.height, width, TopCentre.LineTop - TopCentre.Lift, height, l, t, r, bt) : 0f;

        private void PaintLine(float now, float h, IHudBoard boardBox, VanillaHudStyle.Palette palette)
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
            bool calm = AvFxDriver.ReducedMotion;
            Ink(kindWord, tone);
            kindWord.alpha = calm || AlertText.Lit(kind, now - board.Since(kind), inputs.MissileTtiS) ? 1f : 0.15f;
            Ink(middle, VanillaHudStyle.Ink);
            Ink(call, VanillaHudStyle.InkHi);

            AvQuadBuffer b = lineLines.Buffer;
            b.Clear();
            Rgba ink = tone.ToRgba();

            float wing = Flank, gap = 6f;
            AvStrokes.Fill(b, left - wing, rowY - 0.5f, wing + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));
            AvStrokes.Fill(b, right - TopCentre.Pad + gap, rowY - 0.5f, wing + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));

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

        private void Ink(TextMeshProUGUI text, Color c)
        {
            Color opaque = new Color(c.r, c.g, c.b, 1f);
            if (text.color == opaque) return;
            text.color = opaque;
            Material glow = VanillaHudStyle.Glow(fontMaterial, opaque);
            if (glow != null && text.fontSharedMaterial != glow) text.fontSharedMaterial = glow;
        }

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
            if (ring == null || !ring.gameObject.activeSelf || aircraft == null) return;
            float k = view.CanvasSize.y / 1080f;
            if (!view.Valid || !(k > 0.01f)) return;
            float w = view.CanvasSize.x / k, h = 1080f;
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            AvQuadBuffer b = ringLines.Buffer, e = edgeLines.Buffer;
            b.Clear();
            e.Clear();
            int used = 0;
            bool calm = AvFxDriver.ReducedMotion;
            float rx = ThreatRing.WidthShare * w, ry = ThreatRing.HeightShare * h;
            Vector3 ownPos = aircraft.transform.position, ownVelocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
            int n = threats.LiveMissiles(missiles, numbers);
            for (int i = 0; i < n && used < RingMax; i++)
            {
                Vector3 pos = missiles[i].transform.position, rel = pos - ownPos;
                Vector3 velocity = missiles[i].rb != null ? missiles[i].rb.velocity : Vector3.zero;
                float range = rel.magnitude, closure = range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN;
                float tti = ThreatWatch.Tti(range, closure, velocity.magnitude);
                if (!Mark(view, k, pos, w, h, rx, ry, out float angle)) continue;
                float size = ThreatRing.Size(tti);
                Rgba c = palette.Alert.ToRgba().WithAlpha(calm || ThreatRing.Lit(tti, now) ? 1f : 0.25f);
                float rad = angle * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad), r = ThreatRing.Reach(angle, rx, ry) + size * 0.5f;

                AvStrokes.Chevron(b, cos * r, sin * r, size, angle, HudStroke.Standard, c);
                AvStrokes.Chevron(b, cos * (r - size * 0.6f), sin * (r - size * 0.6f), size * 0.75f, angle, HudStroke.Hairline, c.WithAlpha(c.A * 0.55f));
                float glow = ThreatRing.EdgeAlpha(tti);
                if (glow > 0f) EdgeGlow(e, angle, w * 0.5f, h * 0.5f, palette.Alert.ToRgba().WithAlpha(glow));
                int seconds = float.IsFinite(tti) ? Mathf.Clamp(Mathf.CeilToInt(tti), 0, 999) : 0;

                bool inward = sin > 0.6f || sin < -0.6f;
                RingLabel(used++, cos, sin, inward ? r - size * 1.1f - 4f : r + size * 0.5f + 6f, numbers[i] * 1000 + seconds, numbers[i], seconds, c, inward);
            }
            System.Array.Clear(missiles, 0, missiles.Length);
            if (used < RingMax && threats.TryLock(now, out Unit emitter, out _) && Mark(view, k, emitter.transform.position, w, h, rx, ry, out float lockAngle))
            {
                Rgba c = palette.Warning.ToRgba();
                float rad = lockAngle * Mathf.Deg2Rad, cos = Mathf.Cos(rad), sin = Mathf.Sin(rad), r = ThreatRing.Reach(lockAngle, rx, ry) + 8f;
                AvStrokes.Diamond(b, cos * r, sin * r, 7f, HudStroke.Standard, c);
                if (ringLabels[used].gameObject.activeSelf) ringLabels[used].gameObject.SetActive(false);
                used++;
            }
            edgeLines.Commit();
            RingMarks = used;
            for (int i = used; i < RingMax; i++)
                if (ringLabels[i].gameObject.activeSelf) ringLabels[i].gameObject.SetActive(false);
            ringLines.Commit();
        }

        private static void EdgeGlow(AvQuadBuffer e, float angleDeg, float hw, float hh, Rgba c)
        {
            Rgba clear = c.WithAlpha(0f);
            if (ThreatRing.ExitsSide(angleDeg, hw, hh, out float ex, out float ey))
            {
                float sx = ex > 0f ? hw : -hw, ix = ex > 0f ? hw - EdgeDepth : -hw + EdgeDepth, reach = hh * 0.45f;
                float y0 = Mathf.Max(-hh, ey - reach), y1 = Mathf.Min(hh, ey + reach);
                e.Add(sx, ey, sx, y1, ix, y1, ix, ey, c, clear, clear, clear);
                e.Add(sx, y0, sx, ey, ix, ey, ix, y0, clear, c, clear, clear);
            }
            else
            {
                float sy = ey > 0f ? hh : -hh, iy = ey > 0f ? hh - EdgeDepth : -hh + EdgeDepth, reach = hw * 0.3f;
                float x0 = Mathf.Max(-hw, ex - reach), x1 = Mathf.Min(hw, ex + reach);
                e.Add(ex, sy, x1, sy, x1, iy, ex, iy, c, clear, clear, clear);
                e.Add(x0, sy, ex, sy, ex, iy, x0, iy, clear, c, clear, clear);
            }
        }

        private static bool Mark(in HudView view, float k, Vector3 world, float w, float h, float rx, float ry, out float angle)
        {
            Vector3 local = view.Cam.transform.InverseTransformPoint(world);
            float sx = 0f, sy = 0f;
            if (local.z > 0f && view.Project(world, out Vector2 c))
            {
                sx = c.x / k;
                sy = c.y / k;
            }
            return ThreatRing.Place(local.x, local.y, local.z, sx, sy, rx, ry, w * 0.5f, h * 0.5f, out angle);
        }

        private void RingLabel(int slot, float cos, float sin, float r, int key, int number, int seconds, Rgba c, bool inward = false)
        {
            TextMeshProUGUI label = ringLabels[slot];
            if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
            if (ringKeys[slot] != key)
            {
                ringKeys[slot] = key;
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
            var colour = new Color(c.R, c.G, c.B, c.A);
            if (label.color != colour) label.color = colour;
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
            float age = now - c.At, s = AvFxDriver.ReducedMotion ? 1f : ShotCallouts.Scale(age);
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
                ThreatList list = NativeRefs.Get(ThreatListRef, SceneSingleton<CombatHUD>.i);
                if (list == null || (nativeList = list.gameObject.AddComponent<CanvasGroup>()) == null) return;
                nativeList.blocksRaycasts = false;
            }
            float alpha = hide ? 0f : 1f;
            if (nativeList.alpha != alpha) nativeList.alpha = alpha;
        }

        internal static RectTransform Holder(RectTransform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            return rect;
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
}
