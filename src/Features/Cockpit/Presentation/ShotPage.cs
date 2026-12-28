using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Lists the player's own missiles and bombs in flight in the FIRES panel, with a line to impact, countdown, pitbull ripple
/// and hit, miss or defeated result, and calls AWAY and PITBULL.
/// </summary>
internal sealed class ShotPage : ScopePageBase
{
    private const int Cap = ShotLedger.Capacity;
    private readonly ShotList list = new ShotList();
    private readonly int[] seenId = new int[Cap], pitSaid = new int[Cap];
    private readonly ShotState[] resultState = new ShotState[Cap];
    private readonly float[] hitTicks = new float[Cap];
    private ShotScope d;
    private bool live;
    private float polledAt;
    private string headlineText, hitsText;
    private int headlineKey = -1, hitsKey = -1;

    public float Height => list.Height;

    public override ScopePage Id => ScopePage.Shot;

    public override string Title => MfdStrings.Scope.Shot;

    public override string IdleWord => MfdStrings.Scope.ShotIdleStatus;

    public override string IdleHint => MfdStrings.Scope.ShotIdleHint;

    // Default animates its flight lines, so it repaints with the live pages while a shot flies or its result shows.
    public override bool Fast => live && HudLooks.Default;

    public override bool Poll(in ScopeEnv env)
    {
        if (!ScopeBus.TryRead(out d))
        {
            if (live)
            {
                Array.Clear(seenId, 0, Cap);
                Array.Clear(pitSaid, 0, Cap);
                Array.Clear(resultState, 0, Cap);
                list.Read(default);
            }
            live = false;
            return false;
        }
        // Snapshot names, states and whole seconds at the board's normal poll rate.
        // Animation repaints can then reuse the same rows as the layout pass.
        list.Read(d);
        polledAt = env.Now;
        live = list.Count > 0;
        Edges(env);
        return live;
    }

    private void Edges(in ScopeEnv env)
    {
        for (int i = 0; i < d.MissileCount; i++)
        {
            ShotMissile m = d.Missiles[i];
            if (!Has(seenId, m.Id))
            {
                Add(seenId, m.Id);
                env.Notice?.Invoke("shot", HudTone.Info, (m.Kind == ShotKind.Bomb ? "RELEASE " : "AWAY ") + m.Full, (uint)m.Target < (uint)d.TargetCount ? d.Targets[m.Target].Name : null);
            }
            if (m.Pitbull && m.Arh && !Has(pitSaid, m.Id))
            {
                Add(pitSaid, m.Id);
                if (m.PitbullS < 2f) env.Notice?.Invoke("shot", HudTone.Info, "PITBULL. " + m.Short + " ACTIVE", (uint)m.Target < (uint)d.TargetCount ? d.Targets[m.Target].Name : null);
            }
        }
        for (int k = 0; k < d.CellCount; k++)
        {
            ShotCell c = d.Cells[k];
            if (k >= resultState.Length) break;
            bool resolved = c.State == ShotState.Hit || c.State == ShotState.Miss || c.State == ShotState.Defeated;
            if (resolved && c.AgeS < 1f && resultState[k] != c.State && c.State != ShotState.Miss)
                env.Notice?.Invoke("shot", c.State == ShotState.Hit ? HudTone.Info : HudTone.Caution, c.Name + (c.State == ShotState.Hit ? " HIT" : " DEFEATED"), null);
            resultState[k] = c.State;
        }
    }

    private static bool Has(int[] set, int id)
    {
        for (int i = 0; i < set.Length; i++) if (set[i] == id) return true;
        return false;
    }

    private static void Add(int[] set, int id)
    {
        for (int i = 0; i < set.Length; i++) if (set[i] == 0) { set[i] = id; return; }
        Array.Copy(set, 1, set, 0, set.Length - 1);
        set[set.Length - 1] = id;
    }

    public override ScopeHeadline Headline()
    {
        if (!live) return default;
        int key = list.Active * (Cap + 1) + list.Hidden;
        if (headlineKey != key)
        {
            headlineKey = key;
            if (list.Hidden > 0) headlineText = ScopeStr.Cat("", list.Count, " SHOWN  +", list.Hidden, " MORE").ToString();
            else headlineText = list.Active == 0 ? "RECENT" : ScopeStr.Cat("", list.Active, " IN FLIGHT").ToString();
        }
        return new ScopeHeadline { Text = headlineText, Tone = Ink };
    }

    public override int Gauges(GaugeSpec[] into)
    {
        if (!live) return 0;
        int n = 0;
        int hits = 0, shots = 0;
        for (int i = 0; i < d.CellCount; i++)
        {
            if (d.Cells[i].State == ShotState.InFlight || d.Cells[i].State == ShotState.Empty) continue;
            shots++;
            if (d.Cells[i].State == ShotState.Hit) hits++;
        }
        if (shots > 0)
        {
            int key = hits * 100 + shots;
            if (key != hitsKey)
            {
                hitsKey = key; hitsText = ScopeStr.Cat("", hits, "/", shots, null).ToString();
                for (int t = 1; t < shots && t <= hitTicks.Length; t++) hitTicks[t - 1] = (float)t / shots;
            }
            into[n++] = new GaugeSpec { Id = "hits", Label = MfdStrings.Scope.Hits, Kind = GaugeKind.Bar, Value = (float)hits / shots, Text = hitsText, Tone = Ink, Ticks = hitTicks, TickCount = Math.Min(shots - 1, hitTicks.Length), TickTone = Bg };
        }
        return n;
    }

    public override void Paint(ScopeCanvas g, in PagePaint p)
    {
        if (!live) return;
        if (HudLooks.Default) { PaintLines(g, p); return; }
        const float targetX = 132f, stateX = 276f;
        float right = p.W - 2f, y = p.SafeTop + 8f;
        g.Text(Title, 0f, y, Dim);
        g.Text(MfdStrings.Scope.Target, targetX, y, Dim);
        g.Text("STATUS", stateX, y, Dim);
        g.Text("TIME", right, y, Dim, HudType.Label, ScopeAlign.Right);
        if (g.Furniture) g.Line(0f, y + 9f, p.W, y + 9f, Faint, 0.55f);

        float advance = ScopeCanvas.TextW("M", HudType.Body);
        // A wide ellipsis and the board's bold glyphs need more than a single character gap.
        Span<char> name = stackalloc char[(int)((targetX - 24f) / advance)];
        Span<char> target = stackalloc char[(int)((stateX - targetX - 24f) / advance)];
        for (int i = 0; i < list.Count; i++)
        {
            ShotList.Row row = list[i];
            y = p.SafeTop + (i + 1.5f) * ShotList.Pitch;
            bool active = row.State == ShotState.InFlight;
            g.Text(name.Slice(0, ShotList.Label(row.Name, name)), 0f, y, active ? Hi : Ink, HudType.Body);
            if (active) g.Text(target.Slice(0, ShotList.Label(row.Target, target)), targetX, y, Ink, HudType.Body);
            ScopeTone tone = row.Lost || row.State == ShotState.Defeated ? Amber : row.State == ShotState.Hit ? Hi : Ink;
            g.Text(Status(row), stateX, y, tone, HudType.Body);
            if (row.Seconds < 0) continue;
            ReadOnlySpan<char> time = row.Seconds > 999 ? ">999S" : ScopeStr.Cat("", row.Seconds, MfdStrings.Scope.S);
            g.Text(time, right, y, Hi, HudType.Value, ScopeAlign.Right);
        }
    }

    // Default draws each shot as its flight: the target, a line to impact with the missile riding it, then the time or the result.
    private const float LineX = 160f, EndW = 72f, BurstS = 0.7f;

    private void PaintLines(ScopeCanvas g, in PagePaint p)
    {
        float x0 = LineX, x1 = p.W - EndW, right = p.W - 2f, since = p.Now - polledAt;
        Span<char> label = stackalloc char[(int)((LineX - 24f) / ScopeCanvas.TextW("M", HudType.Body))];
        for (int i = 0; i < list.Count; i++)
        {
            ShotList.Row row = list[i];
            float y = p.SafeTop + (i + 0.5f) * ShotList.Pitch;
            bool flying = row.State == ShotState.InFlight && !row.Lost;
            float age = row.AgeS + since, fade = row.State == ShotState.InFlight ? 1f : 1f - ScopeCanvas.Seg(age, ShotMath.ResultS - 1.2f, ShotMath.ResultS);
            g.Text(label.Slice(0, ShotList.Label(row.Target ?? row.Name, label)), 0f, y, flying ? Ink : Dim, HudType.Body, ScopeAlign.Left, false, fade);
            if (flying)
            {
                Flight(g, row, x0, x1, y, p.Now, row.PitbullS + since);
                if (row.Seconds < 0) continue;
                ReadOnlySpan<char> time = row.Seconds > 999 ? ">999S" : ScopeStr.Cat("", row.Seconds, MfdStrings.Scope.S);
                g.Text(time, right, y, Hi, HudType.Value, ScopeAlign.Right);
                continue;
            }
            Outcome(g, row, x0, x1, y, age, fade);
            bool hit = row.State == ShotState.Hit;
            g.Text(Status(row), right, y, row.Lost ? Amber : hit ? Hi : Dim, HudType.Label, ScopeAlign.Right, hit, fade);
        }
    }

    private static void Flight(ScopeCanvas g, in ShotList.Row row, float x0, float x1, float y, float now, float pitbullS)
    {
        float hx = x0 + (x1 - x0) * Math.Max(0f, Math.Min(1f, row.Frac));
        // Ahead: dashes drift while the missile still rides the pilot's guidance, solid once its own seeker has the target.
        if (x1 > hx)
        {
            if (row.Seeking) g.Line(hx, y, x1, y, Dim, 0.8f);
            else g.Line(hx, y, x1, y, Dim, 0.7f, 1f, 3f, 4f, -now * 8f);
        }
        g.Line(x1, y - 4f, x1, y + 4f, Dim);
        // Behind: a faint wake that brightens into the head, which breathes.
        float t0 = Math.Max(x0, hx - 48f), t1 = Math.Max(x0, hx - 20f);
        if (t0 > x0) g.Line(x0, y, t0, y, Ink, 0.25f);
        if (t1 > t0) g.Line(t0, y, t1, y, Hi, 0.45f);
        if (hx > t1) g.Line(t1, y, hx, y, Hi, 0.9f, 1.5f);
        g.Ring(hx, y, 6f, Hi, 0.12f + 0.2f * ScopeCanvas.Pulse(now, 1.2f));
        g.Diamond(hx, y, 3f, Hi, true);
        // Pitbull: one ripple off the head as the missile's own seeker takes over.
        if (pitbullS < 0.8f) g.Ring(hx, y, 3f + 14f * CueTimeline.EaseOut(pitbullS / 0.8f), Hi, 1f - pitbullS / 0.8f);
    }

    private static void Outcome(ScopeCanvas g, in ShotList.Row row, float x0, float x1, float y, float age, float fade)
    {
        if (row.State == ShotState.Hit)
        {
            // A hit fills the line and bursts at its end before the row fades.
            g.Line(x0, y, x1, y, Hi, 0.7f * fade);
            g.Diamond(x1, y, 3f, Hi, true, fade);
            float t = age / BurstS;
            if (t >= 1f) return;
            float e = CueTimeline.EaseOut(t);
            g.Ring(x1, y, 3f + 16f * e, Hi, 1f - t);
            for (int k = 0; k < 4; k++)
            {
                ScopeCanvas.Polar(45f + 90f * k, 1f, out float dx, out float dy);
                g.Line(x1 + dx * (5f + 8f * e), y + dy * (5f + 8f * e), x1 + dx * (9f + 12f * e), y + dy * (9f + 12f * e), Hi, 1f - t);
            }
            return;
        }
        // Lost, missed or defeated: the line breaks up and fades, and a cross closes a finished one.
        ScopeTone tone = row.Lost ? Amber : Dim;
        g.Line(x0, y, x1, y, tone, 0.6f * fade, 1f, 3f, 3f + 5f * ScopeCanvas.Seg(age, 0f, 1.2f));
        if (!row.Lost) g.Cross(x1, y, 4f, tone, fade);
    }

    private static string Status(in ShotList.Row row) => row.State switch
    {
        ShotState.Hit => MfdStrings.Scope.Hit,
        ShotState.Defeated => MfdStrings.Scope.Defeated,
        ShotState.Miss => MfdStrings.Scope.Miss,
        _ => row.Lost ? "LOST" : row.Phase ?? "IN FLT"
    };
}
