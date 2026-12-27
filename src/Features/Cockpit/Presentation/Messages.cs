using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Kills, captures and arrivals at the top left, in place of the game's flat message bar. Rows fade out by themselves.</summary>
internal sealed class EventRows
{
    private const int FindTries = 6;
    private const float FindSeconds = 2f;

    private static readonly string[] Repeats = { "", "", "x2", "x3", "x4", "x5", "x6", "x7", "x8", "x9+" };

    // What happened, readable before the words are: by EventClass a dot, diamond, cross, box, falling arrow, flag, ring and speech bubble.
    private static readonly float[][] Marks =
    {
        new[] { -0.3f, 0f, 0.3f, 0f },
        new[] { 0f, -1f, 1f, 0f, 0f, 1f, -1f, 0f, 0f, -1f },
        new[] { -0.9f, -0.9f, 0.9f, 0.9f, 0f, 0f, 0.9f, -0.9f, -0.9f, 0.9f },
        new[] { -0.8f, -0.8f, 0.8f, -0.8f, 0.8f, 0.8f, -0.8f, 0.8f, -0.8f, -0.8f },
        new[] { 0f, -1f, 0f, 1f, 0.8f, 0.1f, 0f, 1f, -0.8f, 0.1f },
        new[] { -0.7f, 1f, -0.7f, -1f, 0.9f, -0.5f, -0.7f, 0f },
        new[] { 0f, -0.9f, 0.65f, -0.65f, 0.9f, 0f, 0.65f, 0.65f, 0f, 0.9f, -0.65f, 0.65f, -0.9f, 0f, -0.65f, -0.65f, 0f, -0.9f },
        new[] { -1f, -0.8f, 1f, -0.8f, 1f, 0.5f, 0f, 0.5f, -0.5f, 1.1f, -0.5f, 0.5f, -1f, 0.5f, -1f, -0.8f },
    };
    private const float Lead = 32f;

    private readonly EventLog log = EventFeed.Log;
    private readonly EventRow[] rows = new EventRow[EventLog.Capacity];
    private readonly NativeScreenCorners native = new NativeScreenCorners();
    private GlassPen pen;
    private float nextFind;
    private int finds;

    /// <summary>True while a row types itself in or fades, so the log wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    public void Frame(bool want, BoardDeclutter level, int hidden)
    {
        if (!native.Complete && finds < FindTries && Time.unscaledTime >= nextFind)
        {
            nextFind = Time.unscaledTime + FindSeconds;
            finds++;
            native.Find();
        }
        float clock = Time.timeSinceLevelLoad;
        log.Tick(clock);
        // The game's bar comes back while the player types and whenever the log missed a message.
        bool charge = log.Healthy(clock, native.FeedHasText) && want && native.FeedUp && !native.Typing && GlassPen.Ready(ref pen, HudLayer.Data, "Events");
        native.HidePlate(charge);
        native.HideText(charge);
        HudZones.FeedBottom = charge || !native.FeedUp ? float.NegativeInfinity : native.FeedBottomPx() * HudGlass.Height / Mathf.Max(1, Screen.height) - 540f;
        if (pen != null && pen.Alive) pen.Show(charge ? 1f : 0f);
        Moving = false;
        if (!charge) return;

        pen.Begin();
        ZoneRect zone = HudGlass.Zone(HudZone.Log);
        int chars = Mathf.Max(16, (int)((zone.W - Lead - 8f) / pen.Width(1, GlassType.Label)));
        if (chars != EventFeed.LineChars)
        {
            EventFeed.LineChars = chars;
            log.Refit(chars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft());
        }
        int n = log.Select(clock, level, rows, hidden);
        for (int i = 0; i < n; i++) Row(rows[i], zone.X, zone.Y + (i + 0.5f) * HudZones.Row * pen.K, clock);
        pen.End();
    }

    private void Row(EventRow row, float x, float y, float clock)
    {
        EventLine line = row.Line;
        float step = pen.Width(1, GlassType.Label), h = HudZones.Row * pen.K, alpha = row.Alpha(clock), typed = AvMotion.ReducedMotion ? 1f : row.Wipe(clock);
        int cells = line.Chars + (line.Truncated ? 2 : 0) + (row.Repeat > 1 ? 4 : 0), budget = typed < 1f ? Mathf.CeilToInt(typed * cells) : int.MaxValue;
        Moving |= typed < 1f || alpha < 1f;
        pen.Alpha = alpha;
        pen.Fill(x, y - h * 0.5f, Lead + cells * step + 8f, h - 2f, ScopeTone.Plate);
        // Only the pilot's own events are coloured and carry a bar; what others do must not compete with a caution.
        ScopeTone tone = !line.Own ? ScopeTone.Ink : line.Class == EventClass.Crash ? ScopeTone.Red : line.Class == EventClass.Kill || line.Class == EventClass.Demo ? ScopeTone.Amber : ScopeTone.Hi;
        if (line.Own) pen.Fill(x, y - h * 0.5f, 4f, h - 2f, tone);
        pen.Shape(Marks[(int)line.Class], x + 18f, y, 6f, 6f, 0f, tone, 1f, GlassType.Thin, closed: false);
        x += Lead;
        bool bright = row.Bright(clock);
        foreach (EventSpan span in line.Spans)
        {
            if (budget <= 0) return;
            if (span.Swatch)
            {
                pen.Swatch(x, y - 5f * pen.K, 5f, 10f * pen.K, new Rgba((span.Rgb >> 16 & 255) / 255f, (span.Rgb >> 8 & 255) / 255f, (span.Rgb & 255) / 255f));
                x += step;
                budget--;
            }
            x += Type(span.Text, x, y, span.Own || bright && span.Role == EventRole.Name ? ScopeTone.Hi : span.Role == EventRole.Verb ? ScopeTone.Dim : ScopeTone.Ink, ref budget);
        }
        if (line.Truncated) x += Type("…", x, y, ScopeTone.Dim, ref budget);
        if (row.Repeat > 1) Type(Repeats[Mathf.Min(row.Repeat, Repeats.Length - 1)], x + step, y, ScopeTone.Ink, ref budget);
    }

    private float Type(string text, float x, float y, ScopeTone tone, ref int budget)
    {
        int n = Mathf.Min(text.Length, budget);
        budget -= n;
        return n <= 0 ? 0f : pen.Text(text.AsSpan(0, n), x, y, GlassType.Label, tone);
    }

    public void Release()
    {
        native.HidePlate(false);
        native.HideText(false);
        HudZones.FeedBottom = float.NegativeInfinity;
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Destroy()
    {
        Release();
        native.Dispose();
        log.Clear();
        finds = 0;
    }
}

/// <summary>Under the nose, what the mod has to say: the most urgent notice, else a standing prompt. The second row carries the rest of it.</summary>
internal sealed class NoticeLine
{
    private GlassPen pen;

    public void Frame(bool want, bool twoRows, in TickerLine line)
    {
        want = want && !string.IsNullOrEmpty(line.Text) && GlassPen.Ready(ref pen, HudLayer.Data, "Notice");
        if (pen != null && pen.Alive) pen.Show(want ? 1f : 0f);
        if (!want) return;
        ZoneRect zone = HudGlass.Zone(HudZone.Notice);
        // Red belongs to the alert lane, so a warning that is only a notice stays amber.
        ScopeTone tone = line.Tone == HudTone.Caution || line.Tone == HudTone.Warning ? ScopeTone.Amber : line.Tone == HudTone.Ready ? ScopeTone.Hi : ScopeTone.Ink;
        int budget = NoticeTicker.Budget(line.Tone), pages = NoticeTicker.PageCount(line.Text, budget), rest = pages - 1 + (string.IsNullOrEmpty(line.Detail) ? 0 : NoticeTicker.PageCount(line.Detail, budget));
        string head = twoRows ? NoticeTicker.Page(line.Text, 0, budget) : NoticeTicker.Words(line), count = NoticeTicker.CountWord(line), more = "";
        if (count != null) head = head + "  " + count;
        if (twoRows && rest > 0)
        {
            int page = 1 + (int)(line.Age / NoticeTicker.PhaseSeconds) % rest;
            more = page < pages ? NoticeTicker.Page(line.Text, page, budget) : NoticeTicker.Page(line.Detail, page - pages, budget);
        }
        pen.Begin();
        float k = pen.K, w = Mathf.Max(pen.Width(head.Length, GlassType.Body), pen.Width(more.Length, GlassType.Label)) + 24f, h = (more.Length > 0 ? 54f : 30f) * k, x = zone.MidX - w * 0.5f;
        pen.Fill(x, zone.Y, w, h, ScopeTone.Plate);
        if (tone == ScopeTone.Amber) pen.Box(x, zone.Y, w, h, tone, 1f, GlassType.Line);
        pen.Text(head, zone.MidX, zone.Y + 15f * k, GlassType.Body, tone, GlassAlign.Center);
        pen.Text(more, zone.MidX, zone.Y + 40f * k, GlassType.Label, ScopeTone.Ink, GlassAlign.Center);
        pen.End();
    }

    public void Hide()
    {
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
