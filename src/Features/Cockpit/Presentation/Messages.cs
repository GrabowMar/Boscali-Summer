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
/// Kills, captures and arrivals at the top left, in place of the game's flat message bar. What happened stands in front;
/// friends carry a blue disc and enemies a red diamond before their name. Rows fade out by themselves.
/// </summary>
internal sealed class EventRows
{
    private const int FindTries = 6;
    private const float FindSeconds = 2f, TagX = HudZones.SignX, WordsX = HudZones.TextX;

    private static readonly string[] Repeats = { "", "", "x2", "x3", "x4", "x5", "x6", "x7", "x8", "x9+" };

    public readonly NativeScreenCorners Native = new NativeScreenCorners();
    private readonly EventLog log = EventFeed.Log;
    private readonly EventRow[] rows = new EventRow[EventLog.Capacity];
    private GlassPen pen, glass, flat;
    private AvHudHost host;
    private float nextFind;
    private int finds;

    /// <summary>True while a row lights up or fades, so the log wants more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    /// <param name="screen">Where a flat canvas for the rows hangs, for when the 3D HUD is down; null draws on the glass.</param>
    public void Frame(bool want, BoardDeclutter level, int hidden, Transform screen = null)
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
        bool charge = log.Healthy(clock, Native.FeedHasText) && want && Native.FeedUp && !Native.Typing && Surface(screen);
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
        pen.Quiet = HudFocus.Quiet;
        int chars = Mathf.Max(16, pen.Cells(plan.Log.W / plan.LeftK - WordsX, GlassType.Body));
        if (chars != EventFeed.LineChars)
        {
            EventFeed.LineChars = chars;
            log.Refit(chars, EventFeed.OwnPlayer(), EventFeed.OwnAircraft());
        }
        int n = log.Select(clock, level, rows, hidden);
        // The same frame as the bar on the other side; without news the corner is open sky.
        if (n > 0)
        {
            pen.Rail(0f, 0f, HudZones.RowH);
            pen.Cap(0f, Mathf.Min(HudZones.ColumnW, plan.Log.W / plan.LeftK));
        }
        float quiet = pen.Quiet;
        for (int i = 0; i < n; i++)
        {
            pen.Quiet = Mathf.Min(quiet, HudFocus.Settle(clock - rows[i].Arrival));
            Row(rows[i], HudZones.TopLine + i * HudZones.TopStep, clock);
        }
        pen.End();
        LeftColumn.Set(LeftBlock.Log, n > 0 ? plan.Log.Bottom : 0f);
    }

    private bool Surface(Transform screen)
    {
        if (screen == null) return GlassPen.Ready(ref glass, HudLayer.Data, "Events") && (pen = glass) != null;
        host ??= AvHudHost.Create("Boscali / Events", screen, 3);
        host.SetVisible(true);
        host.RefreshLikeGlass();
        return GlassPen.Ready(ref flat, host.Data, "Events", flat: true) && (pen = flat) != null;
    }

    private void Row(EventRow row, float y, float clock)
    {
        EventLine line = row.Line;
        float step = pen.Width(1, GlassType.Body), typed = AvMotion.ReducedMotion ? 1f : row.Wipe(clock), x = WordsX;
        bool bright = row.Bright(clock), crash = line.Class == EventClass.Crash;
        pen.Alpha = row.Alpha(clock) * typed;
        Moving |= typed < 1f || pen.Alpha < 1f;

        // Only the pilot's own events stand out; what others do must not compete with a caution.
        ScopeTone tone = !line.Own ? ScopeTone.Ink : crash ? ScopeTone.Red : ScopeTone.Hi;
        bool fresh = line.Own && bright && (crash || line.Class == EventClass.Kill || line.Class == EventClass.Demo);
        if (fresh) pen.Rail(0f, y - HudZones.TopStep * 0.5f, HudZones.TopStep, tone);
        pen.Icon(IconOf(line.Class), TagX, y, 20f, line.Own ? tone : ScopeTone.Dim);

        for (int i = 0; i < line.Spans.Length; i++)
        {
            EventSpan span = line.Spans[i];
            // "A shot down B" is A, an arrow, B.
            if (span.Role == EventRole.Verb && i > 0 && i + 1 < line.Spans.Length && line.Class is EventClass.Kill or EventClass.Demo or EventClass.Intcp)
            {
                pen.Arrow(x + 1.5f * step, y, 90f, 7f, tone, 1f, 0f, fill: true);
                x += 3f * step;
                continue;
            }
            if (span.Swatch)
            {
                ScopeTone side = Side(span.Rgb);
                if (side == ScopeTone.Friend) pen.Disc(x + 3f, y, 4.5f, side);
                else pen.Diamond(x + 3f, y, 5.5f, side, 1f, 0f, fill: true);
                x += step;
            }
            x += Type(span.Text, x, y, span.Own || line.Own || bright && span.Role == EventRole.Name ? ScopeTone.Hi : span.Role == EventRole.Verb ? ScopeTone.Dim : ScopeTone.Ink);
        }
        if (line.Truncated) x += Type("..", x, y, ScopeTone.Dim);
        if (row.Repeat > 1) Type(Repeats[Mathf.Min(row.Repeat, Repeats.Length - 1)], x + step, y, ScopeTone.Ink);
    }

    private static AvIcon IconOf(EventClass c) => c switch
    {
        EventClass.Intcp => AvIcon.Shield,
        EventClass.Kill => AvIcon.Crosshair,
        EventClass.Demo => AvIcon.Bomb,
        EventClass.Crash => AvIcon.Burst,
        EventClass.Capt => AvIcon.Flag,
        EventClass.Net => AvIcon.User,
        EventClass.Comm => AvIcon.Message2,
        _ => AvIcon.InfoCircle,
    };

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

    private float Type(string text, float x, float y, ScopeTone tone) => pen.Text(text, x, y, GlassType.Body, tone);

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
        host?.Destroy();
        host = null;
        pen = flat = null;
        Native.Dispose();
        LeftColumn.Set(LeftBlock.Log, 0f);
        log.Clear();
        finds = 0;
    }
}

/// <summary>What the mod has to say, on the left over the route card: the most urgent notice, else a standing prompt.</summary>
internal sealed class NoticeLine
{
    private const float RowH = 26f, TextX = HudZones.TextX, Pad = 14f;

    private readonly string[] lines = new string[2];
    private GlassPen pen;
    private float rise, foot, height, at;

    /// <summary>True while the notice makes room for itself or gives it back.</summary>
    public bool Moving { get; private set; }

    // The blocks below follow its lower edge, so they glide down as it comes and up again as it goes.
    private void Rise(bool up)
    {
        float now = Time.unscaledTime, step = Mathf.Min(now - at, 0.05f) / BlockGlide.RiseS;
        at = now;
        rise = AvMotion.ReducedMotion ? up ? 1f : 0f : Mathf.MoveTowards(rise, up ? 1f : 0f, step);
        Moving = rise != (up ? 1f : 0f);
        LeftColumn.Set(LeftBlock.Notice, rise <= 0f ? 0f : foot + height * Mathf.SmoothStep(0f, 1f, rise));
    }

    public void Frame(bool want, bool roomy, in TickerLine line)
    {
        want = want && !string.IsNullOrEmpty(line.Text) && GlassPen.Ready(ref pen, HudLayer.Data, "Notice");
        if (!want)
        {
            LeftColumn.NoticeBottom = 0f;
            Rise(false);
            // The words are gone before the blocks below reach their place.
            if (pen != null && pen.Alive) pen.Show(LeftColumn.BootAlpha * Mathf.Clamp01(rise * 2f - 1f));
            return;
        }

        // Red belongs to the alert lane, so a warning that is only a notice stays amber.
        bool warn = line.Tone == HudTone.Caution || line.Tone == HudTone.Warning;
        ScopeTone tone = warn ? ScopeTone.Amber : line.Tone == HudTone.Ready ? ScopeTone.Hi : ScopeTone.Ink;
        HudPlan plan = HudGlass.Plan;
        float k = plan.LeftK, x = TextX, room = (HudZones.KeepLeft(plan.Width) - plan.Left) / k - x - Pad;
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

        float top = LeftColumn.Top(LeftBlock.Notice);
        pen.Place(plan.Left, top, k);
        pen.Begin();
        pen.Rail(0f, 0f, h, tone);
        if (warn)
        {
            pen.Shape(GlassShapes.Triangle, HudZones.SignX, 16f, 9f, 9f, 0f, tone);
            pen.Line(HudZones.SignX, 12f, HudZones.SignX, 17f, tone);
        }
        else pen.Icon(AvIcon.InfoCircle, HudZones.SignX, 15f, 20f, tone);
        float y = 2f + RowH * 0.5f;
        for (int i = 0; i < rows; i++, y += RowH)
        {
            float end = x + pen.Fit(lines[i], x, y, room, GlassType.Body, tone);
            if (i == rows - 1 && count != null) pen.Text(count, end + 2f * pen.Width(1, GlassType.Body), y, GlassType.Body, ScopeTone.Hi);
        }
        pen.Fit(detail, x, y, room, GlassType.Label, ScopeTone.Ink);
        pen.End();
        LeftColumn.NoticeBottom = top + h * k;
        foot = top;
        height = h * k;
        Rise(true);
        pen.Show(LeftColumn.BootAlpha * Mathf.Clamp01(rise * 1.5f));
    }

    public void Hide()
    {
        LeftColumn.Set(LeftBlock.Notice, 0f);
        LeftColumn.NoticeBottom = rise = 0f;
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
