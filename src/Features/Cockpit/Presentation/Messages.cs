using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Kills, captures and arrivals at the top left, in place of the game's flat message bar. What happened stands in a frame in front;
/// friends carry a blue disc and enemies a red diamond before their name. Rows fade out by themselves.
/// </summary>
internal sealed class EventRows
{
    private const int FindTries = 6;
    private const float FindSeconds = 2f, TagW = 57f, WordsX = 60f;

    private static readonly string[] Repeats = { "", "", "x2", "x3", "x4", "x5", "x6", "x7", "x8", "x9+" };

    public readonly NativeScreenCorners Native = new NativeScreenCorners();
    private readonly EventLog log = EventFeed.Log;
    private readonly EventRow[] rows = new EventRow[EventLog.Capacity];
    private GlassPen pen;
    private float nextFind;
    private int finds;

    /// <summary>True while a row types itself in or fades, so the log wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    public void Frame(bool want, BoardDeclutter level, int hidden)
    {
        if (!Native.Complete && finds < FindTries && Time.unscaledTime >= nextFind)
        {
            nextFind = Time.unscaledTime + FindSeconds;
            finds++;
            Native.Find();
        }
        float clock = Time.timeSinceLevelLoad;
        log.Tick(clock);
        // The game's bar comes back while the player types and whenever the log missed a message.
        bool charge = log.Healthy(clock, Native.FeedHasText) && want && Native.FeedUp && !Native.Typing && GlassPen.Ready(ref pen, HudLayer.Data, "Events");
        Native.HidePlate(charge);
        Native.HideText(charge);
        if (pen != null && pen.Alive) pen.Show(charge ? LeftColumn.BootAlpha : 0f);
        Moving = false;
        if (!charge)
        {
            LeftColumn.Set(LeftBlock.Log, Native.Feed.Bottom);
            return;
        }

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Log.X, plan.Log.Y, plan.LeftK);
        pen.Begin();
        pen.Quiet = LeftColumn.Covered ? HudFocus.Low : HudFocus.Quiet;
        int chars = Mathf.Max(16, pen.Cells(plan.Log.W / plan.LeftK - WordsX, GlassType.Body));
        if (chars != EventFeed.LineChars)
        {
            EventFeed.LineChars = chars;
            log.Refit(chars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft());
        }
        int n = log.Select(clock, level, rows, hidden);
        for (int i = 0; i < n; i++) Row(rows[i], (i + 0.5f) * HudZones.LogRow, clock);
        pen.End();
        LeftColumn.Set(LeftBlock.Log, n > 0 ? plan.Log.Y + n * HudZones.LogRow * plan.LeftK : 0f);
    }

    private void Row(EventRow row, float y, float clock)
    {
        EventLine line = row.Line;
        float step = pen.Width(1, GlassType.Body), typed = AvMotion.ReducedMotion ? 1f : row.Wipe(clock), x = WordsX;
        bool bright = row.Bright(clock), crash = line.Class == EventClass.Crash;
        int cells = line.Chars + (line.Truncated ? 2 : 0) + (row.Repeat > 1 ? 4 : 0), budget = typed < 1f ? Mathf.CeilToInt(typed * cells) : int.MaxValue;
        pen.Alpha = row.Alpha(clock);
        Moving |= typed < 1f || pen.Alpha < 1f;

        // Only the pilot's own events stand out; what others do must not compete with a caution.
        ScopeTone tone = !line.Own ? ScopeTone.Ink : crash ? ScopeTone.Red : ScopeTone.Hi;
        bool fresh = line.Own && bright && (crash || line.Class == EventClass.Kill || line.Class == EventClass.Demo);
        if (fresh) pen.Fill(0f, y - 11f, TagW, 22f, tone);
        else pen.Box(0f, y - 11f, TagW, 22f, tone, 0.8f);
        pen.Text(EventWords.Of(line.Class), TagW * 0.5f, y, GlassType.Label, fresh ? ScopeTone.Bg : tone, GlassAlign.Center);

        foreach (EventSpan span in line.Spans)
        {
            if (budget <= 0) return;
            if (span.Swatch)
            {
                ScopeTone side = Side(span.Rgb);
                if (side == ScopeTone.Friend) pen.Disc(x + 3f, y, 4.5f, side);
                else pen.Diamond(x + 3f, y, 5.5f, side, 1f, 0f, fill: true);
                x += step;
                budget--;
            }
            x += Type(span.Text, x, y, span.Own || line.Own || bright && span.Role == EventRole.Name ? ScopeTone.Hi : span.Role == EventRole.Verb ? ScopeTone.Dim : ScopeTone.Ink, ref budget);
        }
        if (line.Truncated) x += Type("..", x, y, ScopeTone.Dim, ref budget);
        if (row.Repeat > 1) Type(Repeats[Mathf.Min(row.Repeat, Repeats.Length - 1)], x + step, y, ScopeTone.Ink, ref budget);
    }

    // The game prints names in the colours of its message theme, and captures in the colour of the faction itself.
    private static ScopeTone Side(int rgb)
    {
        ColorTheme theme = ThemeManager.Active.ColorTheme;
        if (rgb == Rgb(theme.ChatFriendly)) return ScopeTone.Friend;
        if (rgb == Rgb(theme.ChatHostile)) return ScopeTone.Foe;
        Faction own = GameAccess.TryGetLocalFaction(out FactionHQ hq) ? hq.faction : null;
        foreach (Faction faction in FactionRegistry.factions)
            if (rgb == Rgb(faction.color)) return own == null ? ScopeTone.Dim : faction == own ? ScopeTone.Friend : ScopeTone.Foe;
        return ScopeTone.Dim;
    }

    private static int Rgb(Color color)
    {
        Color32 c = color;
        return c.r << 16 | c.g << 8 | c.b;
    }

    private float Type(string text, float x, float y, ScopeTone tone, ref int budget)
    {
        int n = Mathf.Min(text.Length, budget);
        budget -= n;
        return n <= 0 ? 0f : pen.Text(text.AsSpan(0, n), x, y, GlassType.Body, tone);
    }

    public void Release()
    {
        Native.HidePlate(false);
        Native.HideText(false);
        LeftColumn.Set(LeftBlock.Log, Native.Feed.Bottom);
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Destroy()
    {
        Release();
        Native.Dispose();
        LeftColumn.Set(LeftBlock.Log, 0f);
        log.Clear();
        finds = 0;
    }
}

/// <summary>What the mod has to say, on the left over the route card: the most urgent notice, else a standing prompt.</summary>
internal sealed class NoticeLine
{
    private const float RowH = 26f, TextX = 36f, PlainX = 16f, Pad = 14f;

    private readonly string[] lines = new string[2];
    private GlassPen pen;

    public void Frame(bool want, bool roomy, in TickerLine line)
    {
        want = want && !string.IsNullOrEmpty(line.Text) && GlassPen.Ready(ref pen, HudLayer.Data, "Notice");
        if (pen != null && pen.Alive) pen.Show(want ? LeftColumn.BootAlpha : 0f);
        if (!want)
        {
            LeftColumn.Set(LeftBlock.Notice, 0f);
            return;
        }

        // Red belongs to the alert lane, so a warning that is only a notice stays amber.
        bool warn = line.Tone == HudTone.Caution || line.Tone == HudTone.Warning;
        ScopeTone tone = warn ? ScopeTone.Amber : line.Tone == HudTone.Ready ? ScopeTone.Hi : ScopeTone.Ink;
        HudPlan plan = HudGlass.Plan;
        float k = plan.LeftK, x = warn ? TextX : PlainX, room = (HudZones.KeepLeft(plan.Width) - plan.Left) / k - x - Pad;
        // All of it at once where there is room, else one line that turns its pages.
        string detail = null, count = NoticeTicker.CountWord(line);
        int rows = 1;
        if (roomy)
        {
            rows = Mathf.Max(1, TextClean.Wrap(line.Text, Mathf.Min(NoticeTicker.PageChars, pen.Cells(room, GlassType.Body)), lines));
            detail = line.Detail;
        }
        else lines[0] = NoticeTicker.Words(line);

        float widest = 0f;
        for (int i = 0; i < rows; i++) widest = Mathf.Max(widest, pen.Width(lines[i].Length, GlassType.Body));
        if (count != null) widest = Mathf.Max(widest, pen.Width(lines[rows - 1].Length + count.Length + 2, GlassType.Body));
        if (!string.IsNullOrEmpty(detail)) widest = Mathf.Max(widest, pen.Width(detail.Length, GlassType.Label));
        float w = x + Mathf.Min(room, widest) + Pad, h = 4f + RowH * (rows + (string.IsNullOrEmpty(detail) ? 0 : 1));

        // Beside an open menu it stands right over it, else in its own place.
        ZoneRect cover = LeftColumn.Cover;
        float top = LeftColumn.Covered ? cover.Y - HudZones.Gap - h * k : LeftColumn.Top(LeftBlock.Notice);
        pen.Place(LeftColumn.Covered ? cover.X : plan.Left, top, k);
        pen.Begin();
        pen.Halo = false;
        pen.Strip(0f, 0f, w, h, 1f);
        pen.Fill(0f, 0f, 4f, h, tone);
        if (warn)
        {
            pen.Shape(GlassShapes.Triangle, 19f, 16f, 9f, 9f, 0f, tone);
            pen.Line(19f, 12f, 19f, 17f, tone);
        }
        float y = 2f + RowH * 0.5f;
        for (int i = 0; i < rows; i++, y += RowH)
        {
            float end = x + pen.Fit(lines[i], x, y, room, GlassType.Body, tone);
            if (i == rows - 1 && count != null) pen.Text(count, end + 2f * pen.Width(1, GlassType.Body), y, GlassType.Body, ScopeTone.Hi);
        }
        pen.Fit(detail, x, y, room, GlassType.Label, ScopeTone.Ink);
        pen.End();
        LeftColumn.Set(LeftBlock.Notice, LeftColumn.Covered ? 0f : top + h * k);
    }

    public void Hide()
    {
        LeftColumn.Set(LeftBlock.Notice, 0f);
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
