using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed class VisorBootHud
    {
        private const int Quads = 96;

        private const float Pt = 16.8f, TitlePt = 14f, OnlinePt = 19f, Row = 21f, TitleY = 600f, FirstY = 632f, Advance = Pt * ScopeText.DesignAdvance;
        private const string Title = "VISOR SELF-TEST · HMD-9";

        private readonly VisorBootClock clock = new VisorBootClock();
        private readonly BootLine[] lines = new BootLine[VisorBoot.MaxLines];
        private readonly char[] buf = new char[VisorBoot.Cols + 8];
        private readonly char[] online = new char[48];
        private RectTransform canvasRoot, root;
        private AvVector mesh;
        private ScopeText text;
        private int lineCount, onlineLen, resolvedHeard, startedHeard;
        private float lastK, t;
        private bool collapsedHeard, onlineBeat, alignHeard;

        public bool Active => clock.Active;
        public BootMode Mode => clock.Mode;

        public float Age => clock.Active ? t : 0f;
        internal int LineCount => lineCount;
        internal bool Shown => root != null && root.gameObject.activeSelf;

        public float Progress(BootGroup group) => clock.Active ? VisorBoot.Reveal(clock.Mode, group, t) : 1f;

        public float Alpha(BootGroup group) => clock.Active ? VisorBoot.Flicker(VisorBoot.Reveal(clock.Mode, group, t), t) : 1f;

        public bool TakeOnlineBeat() { bool b = onlineBeat; onlineBeat = false; return b; }

        public void Begin(BootMode mode, float time, in BootInputs inputs, string callsign)
        {
            lineCount = mode == BootMode.Full ? VisorBoot.BuildLines(inputs, lines) : 0;
            string tail = mode == BootMode.Full ? "VISOR ONLINE" : "VISOR RESYNC";
            string closing = string.IsNullOrEmpty(callsign) ? tail : tail + " · " + callsign;
            onlineLen = System.Math.Min(closing.Length, online.Length);
            closing.CopyTo(0, online, 0, onlineLen);
            resolvedHeard = startedHeard = 0;
            collapsedHeard = onlineBeat = alignHeard = false;
            clock.Start(mode, time);
            t = 0f;
            PlaySound(mode == BootMode.Full ? VisorClip.PowerUp : VisorClip.Resync);
        }

        public void Hold(float seconds, float time) => clock.Hold(seconds, time);

        public bool Step(float time, bool allowed, bool warning)
        {
            if (!clock.Step(time, allowed, warning)) { Hide(); return false; }
            t = clock.Age(time);
            if (Ensure()) Paint();
            return true;
        }

        public void Abort()
        {
            clock.Cut();
            Hide();
        }

        public void Hide()
        {
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        private bool Ensure()
        {
            if (root != null && canvasRoot != null) return true;
            root = null;
            if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return false;
            canvasRoot = (RectTransform)canvas.transform;
            VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
            root = CombatAlerts.Holder(BoscaliSummer.Core.Ui.HudLayer.Ensure() ? BoscaliSummer.Core.Ui.HudLayer.Static : canvasRoot, "BoscaliBoot");
            mesh = AvVector.Create(root, "Boot", Quads, HudGlow.Stroke, HudGlow.Alpha);
            text = new ScopeText(CombatAlerts.Holder(root, "Words"), font, fontMaterial);
            lastK = 0f;
            return true;
        }

        private void Paint()
        {
            float k = canvasRoot.rect.height / 1080f;
            if (!(k > 0.01f)) return;
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
            if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
            float refW = canvasRoot.rect.width / k;
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            Color ink = palette.AllClear;
            Color bright = VanillaHudStyle.InkHi;
            BootMode mode = clock.Mode;

            AvQuadBuffer b = mesh.Buffer;
            b.Clear();

            float sweepAlpha = VisorBoot.SweepAlpha(mode, t);
            if (sweepAlpha > 0f)
            {
                float half = VisorBoot.SweepWidth(mode, t) * refW * 0.5f;
                AvStrokes.Line(b, -half, 0f, half, 0f, 2f, bright.ToRgba().WithAlpha(sweepAlpha));
                AvStrokes.Line(b, -half * 0.8f, 4f, half * 0.8f, 4f, 1f, ink.ToRgba().WithAlpha(sweepAlpha * 0.4f));
                AvStrokes.Line(b, -half * 0.8f, -4f, half * 0.8f, -4f, 1f, ink.ToRgba().WithAlpha(sweepAlpha * 0.4f));
            }

            VisorBoot.Align(mode, t, out float box, out float alignAlpha);
            if (!alignHeard && t >= VisorBoot.AlignLockS(mode)) { alignHeard = true; PlaySound(VisorClip.Align); }
            if (alignAlpha > 0f)
            {
                Rgba c = bright.ToRgba().WithAlpha(alignAlpha);
                const float arm = 12f;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        float cx = sx * box, cy = sy * box;
                        AvStrokes.Line(b, cx, cy, cx - sx * arm, cy, 1.5f, c);
                        AvStrokes.Line(b, cx, cy, cx, cy - sy * arm, 1.5f, c);
                    }
            }

            float left = -VisorBoot.Cols * Advance * 0.5f;
            text.Begin();
            if (VisorBoot.ListShown(mode, t)) PaintList(b, left, ink, bright, palette);
            float onlineAlpha = VisorBoot.OnlineAlpha(mode, t);
            if (onlineAlpha > 0f)
            {
                if (!collapsedHeard)
                {
                    collapsedHeard = true;
                    onlineBeat = true;
                    if (mode == BootMode.Full) PlaySound(VisorClip.Online);
                }

                text.Draw(new System.ReadOnlySpan<char>(online, 0, onlineLen), 0f, FirstY - 540f, OnlinePt, ScopeAlign.Center, ink.WithAlpha(onlineAlpha), false);
                float w = onlineLen * OnlinePt * ScopeText.DesignAdvance;
                AvStrokes.Line(b, -w * 0.5f, Y(FirstY + 13f), w * 0.5f, Y(FirstY + 13f), HudStroke.Hairline, ink.ToRgba().WithAlpha(onlineAlpha * 0.8f));
            }
            if (alignAlpha > 0f)
                text.Draw("ALIGN", 0f, -(box + 12f), 10f, ScopeAlign.Center, bright.WithAlpha(alignAlpha), false);
            text.End();
            mesh.Commit();
        }

        private void PaintList(AvQuadBuffer b, float left, Color ink, Color bright, VanillaHudStyle.Palette palette)
        {
            float width = VisorBoot.Cols * Advance;

            float typedTitle = Mathf.Clamp01((t - VisorBoot.ListStartS + 0.1f) / 0.2f);
            if (typedTitle > 0f)
            {
                int n = Mathf.Min(Title.Length, Mathf.CeilToInt(Title.Length * typedTitle));
                text.Draw(System.MemoryExtensions.AsSpan(Title, 0, n), left, TitleY - 540f, TitlePt, ScopeAlign.Left, bright, false);
                Rgba rule = ink.ToRgba().WithAlpha(0.6f);
                float ruleY = Y(TitleY + 13f), fill = VisorBoot.Progress(lines, lineCount, t) * width;
                AvStrokes.Line(b, left, ruleY, left + width, ruleY, 1f, ink.ToRgba().WithAlpha(0.3f));
                if (fill > 0f) AvStrokes.Line(b, left, ruleY, left + fill, ruleY, 2f, bright.ToRgba());

                float x0 = left - 9f, x1 = left + width + 9f, top = TitleY - 14f, bottom = FirstY + (lineCount - 1) * Row + 13f;
                const float arm = 9f;
                AvStrokes.Line(b, x0, Y(top), x0 + arm, Y(top), 1f, rule); AvStrokes.Line(b, x0, Y(top), x0, Y(top + arm), 1f, rule);
                AvStrokes.Line(b, x1, Y(top), x1 - arm, Y(top), 1f, rule); AvStrokes.Line(b, x1, Y(top), x1, Y(top + arm), 1f, rule);
                AvStrokes.Line(b, x0, Y(bottom), x0 + arm, Y(bottom), 1f, rule); AvStrokes.Line(b, x0, Y(bottom), x0, Y(bottom - arm), 1f, rule);
                AvStrokes.Line(b, x1, Y(bottom), x1 - arm, Y(bottom), 1f, rule); AvStrokes.Line(b, x1, Y(bottom), x1, Y(bottom - arm), 1f, rule);
            }
            int resolved = 0;
            for (int i = 0; i < lineCount; i++)
            {
                BootLine line = lines[i];
                int len = VisorBoot.Left(buf, line, t);
                if (len == 0) continue;
                float y = FirstY + i * Row - 540f;
                text.Draw(new System.ReadOnlySpan<char>(buf, 0, len), left, y, Pt, ScopeAlign.Left, ink.WithAlpha(0.92f), false);
                if (VisorBoot.Resolved(line, t))
                {
                    resolved++;

                    bool snap = t - line.ResolveS < VisorBoot.SnapS;
                    Color word = snap ? Color.Lerp(bright, Color.white, 0.6f) : ToneColour(line.Tone, ink, bright, palette);
                    text.Draw(line.Result, left + (VisorBoot.Cols - line.Result.Length) * Advance, y, Pt, ScopeAlign.Left, word, snap || line.Tone != BootTone.Ok);
                }
                else if (VisorBoot.Typed(line, t))
                {
                    buf[0] = VisorBoot.Spin(t);
                    text.Draw(new System.ReadOnlySpan<char>(buf, 0, 1), left + (VisorBoot.Cols - 1) * Advance, y, Pt, ScopeAlign.Left, bright, false);
                }
            }

            while (startedHeard < lineCount && t >= lines[startedHeard].StartS) { PlaySound(VisorClip.Tick); startedHeard++; }
            while (resolvedHeard < resolved)
            {
                BootLine line = lines[resolvedHeard];
                PlaySound(line.Tone == BootTone.Ok || line.Tone == BootTone.Info ? VisorClip.Ok : VisorClip.Fault);
                resolvedHeard++;
            }
        }

        private static Color ToneColour(BootTone tone, Color ink, Color bright, VanillaHudStyle.Palette p) =>
            tone == BootTone.Bad ? p.Alert : tone == BootTone.Warn ? p.Warning : tone == BootTone.Info ? bright : ink;

        private static float Y(float fromTop) => 540f - fromTop;

        private static void PlaySound(VisorClip clip) => VisorSound.Play(clip);

        public void Destroy()
        {
            clock.Cut();
            if (root != null) Object.Destroy(root.gameObject);
            root = null;
            canvasRoot = null;
        }
    }
}
