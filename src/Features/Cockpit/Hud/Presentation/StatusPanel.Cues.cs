using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Patches;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private const int CueQuads = 120;

        internal struct CueSpot
        {
            public Cue Cue;
            public float Y, TextX, TextW, LeftBar, RightBar, Alpha;
            public int Locked;
        }

        private readonly CueLog cueLog = CueFeed.Log;
        private readonly NativeCues cueNatives = new NativeCues();
        private readonly Cue[] cueShown = new Cue[CueLog.MaxShown];
        private readonly CueSpot[] cueSpots = new CueSpot[CueLog.MaxShown];
        private readonly char[] cueChars = new char[96];
        private RectTransform cueRoot, cueSurface;
        private float cueBottom, cueLit;
        private CanvasGroup cueGroup;
        private AvVector cueVector;
        private ScopeText cueText;
        private ScopeCanvas cueCanvas;

        private int cueCount, cueCharge, cueSig;
        private Vector2 seenCueCanvas;

        private float cueClockOverride = float.NaN;

        private bool cueFinding = true;
        private float cueFindAt;

        private TickerLine noticeLine;
        private bool noticeHas, noticeOn;
        private string tickerWords, tickerCount, tickerSourceText;
        private int tickerSourceCount, tickerSourcePhase;
        private HudTone tickerSourceTone;

        private float CueClock() => float.IsNaN(cueClockOverride) ? Time.timeSinceLevelLoad : cueClockOverride;

        internal int CueDrawn => cueCount;
        internal int CueInCharge => cueCharge;

        private void CueFrame(bool tick)
        {
            float clock = CueClock();
            cueLog.Tick(clock);
            if (cueFinding && !cueNatives.Complete && Time.unscaledTime >= cueFindAt)
            {
                cueFindAt = Time.unscaledTime + 1f;
                try { cueNatives.Find(); }
                catch (Exception e) { cueFinding = false; BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.Cues.Find", e); }
            }
            int charge = 0;
            for (int s = 0; s < 4; s++)
            {
                var source = (CueSource)s;
                if (cueNatives.Held(source) && cueLog.Healthy(source, clock, cueNatives.Showing(source))) charge |= 1 << s;
            }
            CueFeed.Charge = charge;
            BoardDeclutter level = Options.Declutter;
            int shown = charge == 0 ? 0 : cueLog.Select(clock, level, charge, cueShown);
            int signature = CueLog.Signature(clock, level, charge, cueShown, shown) * 31 + (int)(Mathf.Clamp01(Options.Shade) * 100f);
            Vector2 canvasSize = canvasRect.rect.size;
            signature = signature * 31 + Mathf.RoundToInt(LeftHudStack.CueTop);
            noticeOn = noticeHas && Options.ShowTicker && !(rwrOpen && (noticeLine.Channel == "rwr" || noticeLine.Channel == "missile"));
            signature = signature * 31 + NoticeSignature();
            signature = signature * 31 + (routeLive ? 1 : 0);
            if (charge != cueCharge || signature != cueSig || canvasSize != seenCueCanvas || (tick && (shown > 0 || noticeOn)))
            {
                cueCharge = charge;
                cueSig = signature;
                seenCueCanvas = canvasSize;
                try
                {
                    if (charge == 0 && !noticeOn) HideCueTree();
                    else PaintCues(clock, shown);
                }
                catch (Exception e)
                {
                    StandDownCues();
                    BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.Cues", e);
                }
            }
            RouteFrame(tick);

            bool up = cueCharge != 0 && cueRoot != null && cueRoot.gameObject.activeInHierarchy;
            for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, up && (cueCharge >> s & 1) != 0);
        }

        private void HideCueTree()
        {
            if (cueRoot != null) Show(cueRoot, false);
            cueBottom = cueLit = 0f;
            cueCount = 0;
        }

        private void StandDownCues()
        {
            CueFeed.Charge = 0;
            HideCueTree();
            for (int s = 0; s < 4; s++) cueNatives.Hide((CueSource)s, false);
            cueCharge = 0;
            cueSig = 0;
        }

        private bool EnsureCueTree()
        {
            if (cueRoot != null) return true;
            if (canvasRect == null) return false;
            cueRoot = CornerRoot("BoscaliCues");
            cueGroup = cueRoot.gameObject.AddComponent<CanvasGroup>();
            cueGroup.ignoreParentGroups = true;
            cueGroup.interactable = cueGroup.blocksRaycasts = false;
            cueSurface = Pinned(cueRoot, "Cues", false);
            cueVector = AvVector.Create(cueSurface, "Strokes", CueQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            cueText = new ScopeText(Holder(cueSurface, "Words"), font, fontMaterial);
            cueCanvas = new ScopeCanvas(cueVector.Buffer, cueText, "scope.cues");
            PlaceCornerRoots();
            return true;
        }

        private void PaintCues(float clock, int shown)
        {
            if (!EnsureCueTree()) return;
            float k = 1f / baseUnit, canvasW = canvasRect.rect.width, canvasH = canvasRect.rect.height;
            float top = LeftHudStack.CueTop;
            bool furniture = Options.Declutter == BoardDeclutter.Full;
            Show(cueRoot, true);
            PlaceOnGrid(cueSurface, 0f, 0f, Whole(canvasW), Whole(canvasH));
            ScopeCanvas g = cueCanvas;
            g.Furniture = furniture;
            g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
            float inkBottom = 0f, lit = 0f;

            if (shown > 0 && furniture) g.CaptionShelf(CueLayout.Left, top, CueLayout.Width, CueWords.Of(cueShown[0].Class));
            top += CueLayout.ShelfBlock;
            for (int i = 0; i < CueLog.MaxShown; i++)
            {
                cueSpots[i] = default;
                if (i >= shown) continue;
                float y = Mathf.Round(top + CueLayout.Offset(cueShown, i, clock));
                DrawCue(g, i, cueShown[i], y, clock, furniture, out float alpha);
                if (alpha <= 0f) continue;
                inkBottom = Mathf.Max(inkBottom, y + CueLayout.Pitch - 3f);
                lit = Mathf.Max(lit, alpha);
            }
            if (noticeOn)
            {
                ZoneRect zone = HudZones.Ref(HudZone.Notice, canvasW * k);
                float noticeTop = Mathf.Round(HudZones.NoticeTop(Mathf.Max(inkBottom, LeftHudStack.CommsBottom)));
                if (HudZones.NoticeFits(noticeTop, routeLive)) PaintNotice(g, zone.X, noticeTop, zone.W, furniture);
            }
            g.End();
            cueVector.Commit();
            cueCount = shown;
            cueBottom = inkBottom;
            cueLit = lit;
        }

        private string TickerWords(in TickerLine line)
        {
            int phase = NoticeTicker.Phase(line);
            if (tickerWords == null || !ReferenceEquals(tickerSourceText, line.Text) || tickerSourceCount != line.Count ||
                tickerSourcePhase != phase || tickerSourceTone != line.Tone)
            {
                tickerSourceText = line.Text;
                tickerSourceCount = line.Count;
                tickerSourcePhase = phase;
                tickerSourceTone = line.Tone;

                tickerWords = (line.Tone == HudTone.Warning ? "WARNING · " : "") + NoticeTicker.Words(line).ToUpperInvariant();
                tickerCount = NoticeTicker.CountWord(line);
            }
            return tickerWords;
        }

        private static bool NoticeFlashOn() => ((int)(Time.unscaledTime * FlashHz * 2f) & 1) == 0;

        private int NoticeSignature()
        {
            if (!noticeOn) return 0;
            TickerLine line = noticeLine;
            string words = TickerWords(line);
            bool pulse = line.Tone == HudTone.Warning || NoticeTicker.IsFresh(line);
            return unchecked(((words.GetHashCode() * 31 + (tickerCount?.GetHashCode() ?? 0)) * 31 + (int)line.Tone) * 31 + (pulse ? (NoticeFlashOn() ? 2 : 1) : 0));
        }

        private void PaintNotice(ScopeCanvas g, float x, float y, float w, bool furniture)
        {
            TickerLine line = noticeLine;
            ScopeTone tone = SystemsMath.ToneOf(line.Tone);
            bool dip = line.Tone == HudTone.Warning && !NoticeFlashOn();
            float cy = y + 6f, capW = furniture ? Mathf.Ceil(ScopeCanvas.TextW("NOTICE", HudType.Label)) : 0f;
            bool bold = line.Tone != HudTone.Info;
            if (furniture) g.Text("NOTICE", x, cy, Dim, HudType.Label, ScopeAlign.Left, true);
            float tx = furniture ? x + capW + 15f : x + 12f, room = x + w - tx - 4f;
            g.ToneTick(tx - 9f, cy - 6f, tone, dip ? 0.8f : 1f);
            if (tickerCount != null)
            {
                string words = TickerWords(line);
                float countW = ScopeCanvas.TextW(tickerCount, HudType.Label), wordsRoom = room - countW - 10f, wordsW = Mathf.Min(ScopeCanvas.TextW(words, HudType.Body), wordsRoom);
                g.Text(tickerCount, tx + wordsW + 10f, cy, tone, HudType.Label, ScopeAlign.Left, true);
                room = wordsRoom;
            }
            g.FitText(TickerWords(line), tx, cy, room, tone, HudType.Body, HudType.Label, ScopeAlign.Left, bold, dip ? 0.8f : 1f);
        }

        private float DrawCue(ScopeCanvas g, int place, Cue cue, float y, float clock, bool furniture, out float alpha)
        {
            float age = cue.Age(clock), life = cue.Life;
            alpha = CueTimeline.Alpha(age, life);
            if (alpha <= 0f) return 0f;
            bool flash = CueTimeline.Flash(age);
            ScopeTone words = CueTimeline.ToneOf(cue.Severity), line = cue.Severity == CueSeverity.Normal ? Dim : words;
            if (flash) { words = CueTimeline.Raise(words); line = CueTimeline.Raise(line); }
            float size = cue.Severity == CueSeverity.Alert ? cue.Size : Math.Min(cue.Size, HudType.Body);
            bool bold = cue.Severity != CueSeverity.Normal;
            int length = CueDecode.Fill(cueChars, cue.Text, age, cue.Seed);
            float textW = ScopeCanvas.TextW(cue.Text.AsSpan(0, length), size), x = CueLayout.Left, tx = x + CueLayout.TextInset, lift = furniture ? 0f : CueLayout.BareLift;
            float row = y + CueLayout.MessageRow - lift, under = y + CueLayout.UnderlineRow - lift, barTop = y + CueLayout.BracketTop - lift, barBottom = y + CueLayout.BracketBottom - lift;
            float hugL = tx - CueLayout.HugGap, hugR = tx + textW + CueLayout.HugGap, offset = CueTimeline.BracketOffset(age, life), lBar = hugL - offset, rBar = hugR + offset;
            string word = CueWords.Of(cue.Class);
            float shelfW = CueLayout.ShelfWidth(word.Length);

            if (age < CueTimeline.ShowSeconds || offset > 0f)
            {
                g.Line(lBar, barTop, lBar, barBottom, line, alpha);
                g.Line(lBar, barTop, lBar + CueLayout.Arm, barTop, line, alpha);
                g.Line(lBar, barBottom, lBar + CueLayout.Arm, barBottom, line, alpha);
                g.Line(rBar, barTop, rBar, barBottom, line, alpha);
                g.Line(rBar, barTop, rBar - CueLayout.Arm, barTop, line, alpha);
                g.Line(rBar, barBottom, rBar - CueLayout.Arm, barBottom, line, alpha);
            }
            else g.ToneTick(x + 3f, row - 6f, line, alpha);
            g.Text(new ReadOnlySpan<char>(cueChars, 0, length), tx, row, words, size, ScopeAlign.Left, bold, alpha);
            cueSpots[place] = new CueSpot { Cue = cue, Y = y, TextX = tx, TextW = textW, LeftBar = lBar, RightBar = rBar, Alpha = alpha, Locked = CueTimeline.Locked(age, cue.Text.Length) };
            return Math.Max(hugR, furniture ? x + shelfW + 8f : 0f);
        }

        private void DestroyCues()
        {
            CueFeed.Charge = 0;
            cueNatives.Dispose();
            cueLog.Clear();
            if (cueRoot != null) UnityEngine.Object.Destroy(cueRoot.gameObject);
            cueRoot = cueSurface = null;
            cueBottom = cueLit = 0f;
            cueGroup = null;
            cueVector = null;
            cueText = null;
            cueCanvas = null;
            cueCount = cueCharge = cueSig = 0;
            noticeHas = noticeOn = false;
            tickerWords = tickerCount = tickerSourceText = null;
            seenCueCanvas = default;
            Array.Clear(cueSpots, 0, cueSpots.Length);
        }
    }
}
