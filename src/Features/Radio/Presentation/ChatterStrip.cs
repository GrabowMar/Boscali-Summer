using System;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;
using UnityEngine;

namespace BoscaliSummer.Features.Radio.Presentation;

/// <summary>
/// Speech on a dark plate that stands on the lower edge of the screen: the sign of the net on its left, who speaks, the words, and an open question with its keys and the time left for it.
/// It is drawn on the 3D HUD while the pilot has one, else on a flat canvas, so that a scripted line is also seen without an aircraft.
/// </summary>
internal sealed class ChatterStrip
{
    private const int Rows = 1, Parked = 3, MaxLines = 4;
    private const float FadeSeconds = 0.7f, PaintSeconds = 0.1f;
    private const float MaxHeight = 200f, Head = 25f, Size = 22f, LineStep = 28f, RowGap = 4f, PromptH = 40f;
    private const float SignW = 52f, Pad = 10f, MinW = 420f, Cut = 16f;

    private struct Row
    {
        public string Who, Body, Place;
        public int Bearing;
        public string[] Lines;
        public int Count;
        public float Shown, Until;
        public ChatterChannel Channel;
        public ChatterPriority Priority;
        public bool Scripted;
        public readonly float Top => Who.Length > 0 ? Head : 0f;
        public readonly float Height => Top + LineStep * (Count + (Place != null ? 1 : 0));
    }

    private readonly Transform parent;
    private readonly Row[] rows = new Row[Rows];
    private readonly ChatterAired[] parked = new ChatterAired[Parked];
    private AvHudHost host;
    private GlassPen pen;
    private bool onGlass, dirty = true;
    private int used, parkedCount, lineCells = 42;
    private float nextPaint;

    private bool promptOn, promptOpen;
    private float promptFill;
    private string yes, no, answer;

    public ChatterStrip(Transform parent) => this.parent = parent;

    private static float Clock(in Row row) => row.Scripted ? Time.time : Time.unscaledTime;
    private static int Rank(in Row row) => ChatterShed.Rank(row.Scripted, row.Priority);
    private bool HasScripted() { for (int i = 0; i < used; i++) if (rows[i].Scripted) return true; return false; }

    // A warning banner holds the comms: lines wait (newest three) and air in order once it clears.
    public void Show(in ChatterAired line)
    {
        if (!TopCentre.WarningUp && parkedCount == 0) { Air(line); return; }
        if (parkedCount == Parked) { Array.Copy(parked, 1, parked, 0, Parked - 1); parkedCount--; }
        parked[parkedCount++] = line;
    }

    private void Air(in ChatterAired line)
    {
        if (used >= Rows)
        {
            int victim = Victim(used);
            if (ChatterShed.Rank(line.Scripted, line.Priority) < Rank(rows[victim])) return;
            Drop(victim);
        }
        // The header adds only what the words do not say: an AWACS call opens with its callsign and carries its BRA.
        string body = line.Text ?? "", who = Unsaid(line.Speaker, body), role = Unsaid(line.Role, body);
        ref Row row = ref rows[used++];
        row.Channel = ChatterChannels.Of(line.Net, line.Character, line.Event);
        row.Priority = line.Priority;
        row.Scripted = line.Scripted;
        row.Who = role.Length == 0 ? who : who.Length == 0 ? role : who + " / " + role;
        row.Body = ChatterPlace.Take(body, out row.Bearing, out row.Place);
        if (row.Channel == ChatterChannel.Enemy) row.Body = "\"" + row.Body + "\"";
        row.Shown = Clock(row);
        // line.Seconds covers the speech and, for a question, its answer window: the words stay up while the prompt asks.
        row.Until = row.Shown + Mathf.Max(line.Seconds, Mathf.Clamp(body.Length / 15f, 5f, 14f));
        row.Lines ??= new string[MaxLines];
        row.Count = TextClean.Wrap(row.Body, lineCells, row.Lines);
        Shorten();
        dirty = true;
    }

    private static string Unsaid(string text, string body) =>
        string.IsNullOrEmpty(text) || body.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ? "" : text;

    public void Question(bool open, float left, float window, string yesKey, string noKey, string echo)
    {
        bool on = open || !string.IsNullOrEmpty(echo);
        dirty |= on != promptOn || open != promptOpen || on && (yes != yesKey || no != noKey || answer != echo);
        promptOn = on;
        promptOpen = open;
        promptFill = open && window > 0f ? Mathf.Clamp01(left / window) : 0f;
        yes = yesKey ?? "";
        no = noKey ?? "";
        answer = echo ?? "";
        if (on) Shorten();
    }

    private float Height()
    {
        float h = promptOn ? PromptH : 0f;
        for (int i = 0; i < used; i++) h += rows[i].Height + RowGap;
        return h;
    }

    private void Shorten() { while (used > 1 && Height() > MaxHeight) Drop(Victim(used - 1)); }

    private int Victim(int count)
    {
        int victim = 0;
        for (int i = 1; i < count; i++)
            if (Rank(rows[i]) < Rank(rows[victim])) victim = i;
        return victim;
    }

    private void Drop(int index)
    {
        string[] lines = rows[index].Lines;
        for (int i = index + 1; i < used; i++) rows[i - 1] = rows[i];
        rows[--used] = new Row { Lines = lines };
        dirty = true;
    }

    public void Tick(bool flying)
    {
        if (parkedCount > 0 && !TopCentre.WarningUp)
        {
            int n = parkedCount;
            parkedCount = 0;
            for (int i = 0; i < n; i++) Air(parked[i]);
        }
        bool fading = false;
        for (int i = used - 1; i >= 0; i--)
        {
            float over = Clock(rows[i]) - rows[i].Until;
            if (over > FadeSeconds) Drop(i);
            else fading |= over > 0f;
        }
        while (used > Rows) Drop(Victim(used - 1));

        bool show = used > 0 && !ForeignMods.HudOverlaysYielded && !DynamicMap.mapMaximized && (flying || HasScripted()) &&
            TacBoardState.Declutter != BoardDeclutter.Minimal && Surface();
        if (pen != null && pen.Alive) pen.Show(show ? LeftColumn.BootAlpha : 0f);
        if (!show)
        {
            dirty = true;
            return;
        }
        if (dirty || fading || Time.unscaledTime >= nextPaint) Paint();
    }

    // Both canvases are 1080 units high, so one drawing fits either.
    private bool Surface()
    {
        bool want = HudLayer.Enabled && HudLayer.Ensure();
        if (want != onGlass)
        {
            onGlass = want;
            pen?.Destroy();
            pen = null;
        }
        if (!want && (host == null || host.Root == null)) host = AvHudHost.Create("Boscali / Chatter", parent, 3);
        if (host != null && host.Root != null)
        {
            host.SetVisible(!want);
            if (!want) host.RefreshLikeGlass();
        }
        return GlassPen.Ready(ref pen, want ? HudLayer.Data : host.Data, "Radio", flat: !want);
    }

    private void Paint()
    {
        // The map keeps the corner on the left, two camera pictures the one on the right. More lines grow upwards.
        HudPlan plan = HudGlass.Plan;
        const float air = 8f;
        float k = plan.LeftK, from = plan.Left + HudZones.MapW(plan.Width) + air, to = plan.Card(1).X - air, most = Mathf.Min(HudZones.SpeechW, (to - from) / k);
        pen.Place(0f, 0f, k);
        pen.Begin();
        int cells = Mathf.Max(16, pen.Cells(most - SignW - 2f * Pad, Size));
        if (cells != lineCells)
        {
            lineCells = cells;
            for (int i = 0; i < used; i++) rows[i].Count = TextClean.Wrap(rows[i].Body, lineCells, rows[i].Lines);
        }
        float w = Mathf.Max(MinW, promptOn ? SignW + PromptWidth() + 2f * Pad : 0f);
        for (int i = 0; i < used; i++)
        {
            w = Mathf.Max(w, SignW + pen.Width(rows[i].Who.Length, GlassType.Label) + 2f * Pad);
            for (int n = 0; n < rows[i].Count; n++) w = Mathf.Max(w, SignW + pen.Width(rows[i].Lines[n].Length, Size) + 2f * Pad);
            if (rows[i].Place != null) w = Mathf.Max(w, SignW + 24f + pen.Width(rows[i].Place.Length, Size) + 2f * Pad);
        }
        w = Mathf.Min(w, most);
        float h = Height() + 2f * Pad - RowGap;
        pen.Place(Mathf.Clamp(plan.Width * 0.5f - w * k * 0.5f, from, Mathf.Max(from, to - w * k)), HudZones.Floor - h * k, k);

        bool alarm = false;
        float shown = promptOn ? 1f : 0f;
        for (int i = 0; i < used; i++)
        {
            alarm |= Alarm(rows[i]);
            shown = Mathf.Max(shown, 1f - Mathf.Clamp01((Clock(rows[i]) - rows[i].Until) / FadeSeconds));
        }
        pen.Alpha = shown;
        // Shade that fades out, not a plate; the sign stands before a line like the rows at the left edge.
        pen.Soft(-Cut, -4f, w + 2f * Cut, h + 8f, 1.6f);
        pen.Fill(SignW - 12f, Pad, alarm ? 3f : 2f, h - 2f * Pad, alarm ? ScopeTone.Amber : ScopeTone.Ink, alarm ? 1f : 0.6f);

        float y = Pad;
        for (int i = 0; i < used; i++)
        {
            ref Row row = ref rows[i];
            ScopeTone tone = Alarm(row) ? ScopeTone.Amber : ScopeTone.White;
            pen.Icon(IconOf(row.Channel), (SignW - 10f) * 0.5f, y + (row.Height - RowGap) * 0.5f, 24f, tone == ScopeTone.Amber ? tone : ScopeTone.Hi);
            pen.Text(row.Who, SignW, y + 10f, GlassType.Label, tone == ScopeTone.Amber ? tone : ScopeTone.Ink);
            for (int n = 0; n < row.Count; n++) pen.Text(row.Lines[n], SignW, y + row.Top + (n + 0.5f) * LineStep, Size, tone);
            if (row.Place != null)
            {
                // Where it is: an arrow to turn by, then range, height and which way it flies.
                float line = y + row.Top + (row.Count + 0.5f) * LineStep;
                if (GameManager.GetLocalAircraft(out Aircraft own) && own != null) pen.Arrow(SignW + 9f, line, row.Bearing - own.transform.eulerAngles.y, 10f, ScopeTone.White, 1f, 0f, fill: true);
                else pen.Icon(AvIcon.MapPin, SignW + 9f, line, 20f, ScopeTone.White);
                pen.Text(row.Place, SignW + 24f, line, Size, ScopeTone.White);
            }
            y += row.Height + RowGap;
        }
        pen.Alpha = 1f;
        if (promptOn) Prompt(y - RowGap, w);
        pen.End();
        nextPaint = Time.unscaledTime + PaintSeconds;
        dirty = false;
    }

    private static bool Alarm(in Row row) => row.Channel == ChatterChannel.Enemy || row.Priority == ChatterPriority.Emergency;

    private static AvIcon IconOf(ChatterChannel channel) => channel switch
    {
        ChatterChannel.Awacs => AvIcon.RadarDish,
        ChatterChannel.Ground => AvIcon.Tank,
        ChatterChannel.Naval => AvIcon.Ship,
        ChatterChannel.Command => AvIcon.Crest,
        ChatterChannel.Tower => AvIcon.Runway,
        ChatterChannel.Wing => AvIcon.Formation,
        ChatterChannel.Enemy => AvIcon.Skull,
        _ => AvIcon.Headset,
    };

    private const float Wide = 26f, Near = 8f;

    private float PromptWidth() => !promptOpen
        ? pen.Width(MfdStrings.Glass.Answer.Length, GlassType.Label) + Near + pen.Width(answer.Length, GlassType.Body)
        : pen.ChipWidth(yes.Length) + pen.ChipWidth(no.Length) + 2f * Near + Wide + pen.Width(MfdStrings.Glass.Yes.Length + MfdStrings.Glass.No.Length, GlassType.Body);

    // The time left runs out along the edge of the screen.
    private void Prompt(float y, float w)
    {
        float mid = y + PromptH * 0.5f, x = SignW;
        if (!promptOpen)
        {
            x += pen.Text(MfdStrings.Glass.Answer, x, mid, GlassType.Label, ScopeTone.Dim) + Near;
            pen.Text(answer, x, mid, GlassType.Body, ScopeTone.Hi);
            return;
        }
        x += pen.Chip(yes, x, mid, ScopeTone.White, true) + Near;
        x += pen.Text(MfdStrings.Glass.Yes, x, mid, GlassType.Body, ScopeTone.White) + Wide;
        x += pen.Chip(no, x, mid, ScopeTone.White, false) + Near;
        pen.Text(MfdStrings.Glass.No, x, mid, GlassType.Body, ScopeTone.White);
        pen.Progress(0f, y + PromptH + Pad - 5f, w, promptFill, promptFill > 0.33f ? ScopeTone.Ink : ScopeTone.Amber, 5f);
    }

    public void Clear()
    {
        while (used > 0) Drop(used - 1);
        parkedCount = 0;
        promptOn = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void ClearScripted()
    {
        int kept = 0;
        for (int i = 0; i < parkedCount; i++) if (!parked[i].Scripted) parked[kept++] = parked[i];
        parkedCount = kept;
        for (int i = used - 1; i >= 0; i--) if (rows[i].Scripted) Drop(i);
        if (used == 0) Clear();
    }

    public void Destroy()
    {
        Clear();
        pen?.Destroy();
        host?.Destroy();
        pen = null;
        host = null;
    }
}
