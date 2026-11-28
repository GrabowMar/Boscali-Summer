using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Patches;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private const int LogQuads = 96;

        private const float LogSwatch = 4f;

        private readonly EventLog eventLog = EventFeed.Log;
        private readonly EventRow[] logRows = new EventRow[EventLog.Capacity];
        private RectTransform logRoot, logSurface;
        private CanvasGroup logGroup;
        private AvVector logVector;
        private ScopeText logText;
        private ScopeCanvas logCanvas;

        private EventLogPlan logPlan;
        private int logCount;
        private float logLit;

        private bool logCharge;
        private int logSig;

        private float logClockOverride = float.NaN;

        private float LogClock() => float.IsNaN(logClockOverride) ? Time.timeSinceLevelLoad : logClockOverride;

        private bool LogInCharge(bool feedUp)
        {
            float clock = LogClock();
            eventLog.Tick(clock);
            bool healthy = eventLog.Healthy(clock, screenCorners.FeedHasText);
            return feedUp && !screenCorners.Typing && healthy;
        }

        private bool EnsureLogTree()
        {
            if (logRoot != null) return true;
            if (canvasRect == null) return false;
            logRoot = CornerRoot("BoscaliEventLog");
            logGroup = logRoot.gameObject.AddComponent<CanvasGroup>();
            logGroup.ignoreParentGroups = true;
            logGroup.interactable = logGroup.blocksRaycasts = false;
            logSurface = Pinned(logRoot, "Log", false);
            logVector = AvVector.Create(logSurface, "Strokes", LogQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            logText = new ScopeText(Holder(logSurface, "Words"), font, fontMaterial);
            logCanvas = new ScopeCanvas(logVector.Buffer, logText, "scope.eventlog");
            PlaceCornerRoots();
            return true;
        }

        private bool PaintEventLog(float boxLeft, float boxTop)
        {
            if (!EnsureLogTree()) return false;
            float clock = LogClock();
            BoardDeclutter level = Options.Declutter;
            float columnWidth = HudZones.ColumnWidth(canvasRect.rect.width / baseUnit);
            int lineChars = EventLogLayout.LineChars(columnWidth);
            if (lineChars != EventFeed.LineChars) { EventFeed.LineChars = lineChars; eventLog.Refit(lineChars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft()); }
            logCount = eventLog.Select(clock, level, logRows);
            int widest = 0;
            logLit = 0f;
            for (int i = 0; i < logCount; i++)
            {
                widest = Math.Max(widest, logRows[i].Line.Chars + (logRows[i].Line.Truncated ? 2 : 0) + (logRows[i].Repeat > 1 ? 4 : 0));
                logLit = Math.Max(logLit, logRows[i].Alpha(clock));
            }
            logPlan = EventLogLayout.Plan(boxLeft, boxTop, logCount, widest, level, columnWidth);
            LeftHudStack.LogBottom = logPlan.Present ? logPlan.Top + logPlan.Height : 0f;
            Show(logRoot, true);
            PlaceOnGrid(logSurface, 0f, 0f, Whole(canvasRect.rect.width), Whole(canvasRect.rect.height));
            ScopeCanvas g = logCanvas;
            g.Furniture = logPlan.Furniture;
            g.Begin(Palette(), baseUnit, Whole(canvasRect.rect.height), pixel);
            if (logPlan.Present)
            {
                g.CaptionShelf(logPlan.Left, logPlan.Top, logPlan.Width, "DL EVT LOG");
                for (int i = 0; i < logCount; i++) DrawEventRow(g, logPlan, logRows[i], logPlan.RowY(i), clock);
            }
            g.End();
            logVector.Commit();
            return true;
        }

        private static ScopeTone ClassTone(EventClass c)
        {
            switch (c)
            {
                case EventClass.Crash: return Red;
                case EventClass.Kill:
                case EventClass.Demo: return Amber;
                case EventClass.Intcp:
                case EventClass.Capt:
                case EventClass.Comm: return Ink;
                default: return Dim;
            }
        }

        private static readonly string[] RepeatWords = { "", "", "x2", "x3", "x4", "x5", "x6", "x7", "x8", "x9+" };

        private static void DrawEventRow(ScopeCanvas g, in EventLogPlan p, EventRow row, float cy, float clock)
        {
            EventLine line = row.Line;
            string word = EventWords.Of(line.Class);
            float alpha = row.Alpha(clock), wipe = row.Wipe(clock);
            bool bright = row.Bright(clock);
            int total = (p.Furniture ? row.Stamp.Length : 0) + word.Length + line.Chars + (line.Truncated ? 2 : 0);
            int budget = wipe >= 1f ? int.MaxValue : (int)Math.Ceiling(wipe * total);
            if (p.Furniture)
            {
                Reveal(g, row.Stamp, p.StampX, cy, Dim, alpha, ref budget, HudType.Label, false);
            }

            ScopeTone classTone = ClassTone(line.Class);
            g.ToneTick(p.Left + 3f, cy - 6f, classTone, alpha);
            Reveal(g, word, p.ClassX, cy, classTone, alpha, ref budget, HudType.Label, true);
            float x = p.LineX;
            foreach (EventSpan span in line.Spans)
            {
                if (budget <= 0) return;
                if (span.Swatch)
                {
                    g.Swatch(x, cy, LogSwatch, new Rgba(((span.Rgb >> 16) & 255) / 255f, ((span.Rgb >> 8) & 255) / 255f, (span.Rgb & 255) / 255f), alpha);
                    x += EventLogLayout.LineAdvance;
                    budget--;
                }
                ScopeTone tone = bright || span.Own ? Hi : span.Role == EventRole.Verb ? Dim : Ink;
                x = Reveal(g, span.Text, x, cy, tone, alpha, ref budget, HudType.Body, false);
            }
            if (line.Truncated && budget > 0) Reveal(g, "+", x + EventLogLayout.LineAdvance, cy, Dim, alpha, ref budget, HudType.Body, false);
            if (row.Repeat > 1 && budget > 0) Reveal(g, RepeatWords[Math.Min(row.Repeat, RepeatWords.Length - 1)], x + EventLogLayout.LineAdvance * (line.Truncated ? 3f : 1f), cy, Ink, alpha, ref budget, HudType.Label, true);
        }

        private static float Reveal(ScopeCanvas g, string s, float x, float cy, ScopeTone tone, float alpha, ref int budget, float size, bool bold)
        {
            int take = Math.Min(s.Length, budget);
            if (take <= 0 || alpha <= 0f) return x;
            budget -= take;
            ReadOnlySpan<char> shown = s.AsSpan(0, take);
            g.Text(shown, x, cy, tone, size, ScopeAlign.Left, bold, alpha);
            return x + ScopeCanvas.TextW(shown, size);
        }

        private void StandDownLog()
        {
            LeftHudStack.LogBottom = 0f;
            if (logRoot != null) Show(logRoot, false);
            logCharge = false;
            logSig = 0;
        }

        private void DestroyLog()
        {
            LeftHudStack.LogBottom = 0f;
            if (LeftHudStack.Font == font) { LeftHudStack.Font = null; LeftHudStack.FontMaterial = null; }
            eventLog.Clear();
            if (logRoot != null) UnityEngine.Object.Destroy(logRoot.gameObject);
            logRoot = logSurface = null;
            logGroup = null;
            logVector = null;
            logText = null;
            logCanvas = null;
            logPlan = default;
            logCount = 0;
            logLit = 0f;
            logCharge = false;
            logSig = 0;
        }
    }
}
