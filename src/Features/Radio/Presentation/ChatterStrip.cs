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
/// The radio on the left under the event log: who speaks, the words below, and an open question with its keys and the time left for it.
/// It is drawn on the 3D HUD while the pilot has one, else on a flat canvas, so that a scripted line is also seen without an aircraft.
/// </summary>
internal sealed class ChatterStrip
{
    private const int Rows = 3, Parked = 3, MaxLines = 4;
    private const float FadeSeconds = 0.7f, PaintSeconds = 0.1f;
    private const float MaxWidth = 468f, MaxHeight = 200f, Pad = 12f, Head = 36f, LineStep = 24f, RowGap = 6f, PromptH = 38f;

    private struct Row
    {
        public string Tag, Who, Body;
        public string[] Lines;
        public int Count;
        public float Shown, Until;
        public ChatterChannel Channel;
        public ChatterPriority Priority;
        public bool Scripted;
        public readonly float Height => Head + LineStep * Count;
    }

    private readonly Transform parent;
    private readonly Row[] rows = new Row[Rows];
    private readonly ChatterAired[] parked = new ChatterAired[Parked];
    private AvHudHost host;
    private GlassPen pen;
    private bool onGlass, dirty = true;
    private int used, parkedCount, lineCells = 42;
    private float paintedTop, nextPaint;

    private bool promptOn, promptOpen;
    private float promptFill;
    private string yes, no, answer;

    public ChatterStrip(Transform parent) => this.parent = parent;

    private static int Cap => TacBoardState.Declutter == BoardDeclutter.Lean ? 2 : Rows;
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
        if (used >= Cap)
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
        row.Tag = ChatterChannels.Tag(row.Channel);
        row.Who = role.Length == 0 ? who : who.Length == 0 ? role : who + " / " + role;
        row.Body = row.Channel == ChatterChannel.Enemy ? "\"" + body + "\"" : body;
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
        while (used > Cap) Drop(Victim(used - 1));

        bool show = used > 0 && !ForeignMods.HudOverlaysYielded && !DynamicMap.mapMaximized && (flying || HasScripted()) &&
            TacBoardState.Declutter != BoardDeclutter.Minimal && Surface();
        if (pen != null && pen.Alive) pen.Show(show ? LeftColumn.BootAlpha : 0f);
        if (!show)
        {
            LeftColumn.Set(LeftBlock.Comms, 0f);
            dirty = true;
            return;
        }
        float top = LeftColumn.Top(LeftBlock.Comms);
        if (dirty || fading || top != paintedTop || Time.unscaledTime >= nextPaint) Paint(top);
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

    private void Paint(float top)
    {
        HudPlan plan = HudGlass.Plan;
        float k = plan.LeftK, y = 0f;
        pen.Place(plan.Left, top, k);
        pen.Begin();
        int cells = Mathf.Max(16, pen.Cells(Mathf.Min(MaxWidth, plan.Log.W / k) - 2f * Pad, GlassType.Body));
        if (cells != lineCells)
        {
            lineCells = cells;
            for (int i = 0; i < used; i++) rows[i].Count = TextClean.Wrap(rows[i].Body, lineCells, rows[i].Lines);
        }

        // Beside an open menu there is room for the newest line only.
        bool covered = LeftColumn.Covered;
        float quiet = covered || TopCentre.WarningUp ? HudFocus.Low : HudFocus.Quiet;
        for (int i = covered ? used - 1 : 0; i < used; i++)
        {
            ref Row row = ref rows[i];
            bool alarm = row.Channel == ChatterChannel.Enemy || row.Priority == ChatterPriority.Emergency;
            float chip = pen.ChipWidth(row.Tag.Length), widest = chip + 10f + pen.Width(row.Who.Length, GlassType.Label);
            for (int n = 0; n < row.Count; n++) widest = Mathf.Max(widest, pen.Width(row.Lines[n].Length, GlassType.Body));
            float w = Mathf.Min(MaxWidth, widest + 2f * Pad);

            pen.Alpha = 1f - Mathf.Clamp01((Clock(row) - row.Until) / FadeSeconds);
            pen.Glass(0f, y, w, row.Height, 14f, 1f, row.Priority == ChatterPriority.Emergency ? ScopeTone.Amber : ScopeTone.Plate);
            pen.Quiet = quiet;
            pen.Chip(row.Tag, Pad, y + 18f, alarm ? ScopeTone.Amber : ScopeTone.Ink, false);
            pen.Fit(row.Who, Pad + chip + 10f, y + 18f, w - 2f * Pad - chip - 10f, GlassType.Label, ScopeTone.Dim);
            for (int n = 0; n < row.Count; n++)
                pen.Text(row.Lines[n], Pad, y + 42f + n * LineStep, GlassType.Body, alarm ? ScopeTone.Amber : i == used - 1 ? ScopeTone.Hi : ScopeTone.Ink);
            pen.Quiet = 1f;
            y += row.Height + RowGap;
        }
        if (promptOn)
        {
            pen.Alpha = 1f;
            Prompt(y);
            y += PromptH + RowGap;
        }
        pen.End();
        LeftColumn.Set(LeftBlock.Comms, top + (y - RowGap) * k);
        paintedTop = top;
        nextPaint = Time.unscaledTime + PaintSeconds;
        dirty = false;
    }

    // A question is never dimmed: it waits for an answer.
    private void Prompt(float y)
    {
        const float wide = 26f, near = 8f;
        float mid = y + PromptH * 0.5f - 1f, x = Pad;
        if (!promptOpen)
        {
            float label = pen.Width(MfdStrings.Glass.Answer.Length, GlassType.Label) + near;
            pen.Strip(0f, y, 2f * Pad + label + pen.Width(answer.Length, GlassType.Body), PromptH, 1f);
            pen.Text(MfdStrings.Glass.Answer, x, mid, GlassType.Label, ScopeTone.Dim);
            pen.Text(answer, x + label, mid, GlassType.Body, ScopeTone.Hi);
            return;
        }
        float w = 2f * Pad + pen.ChipWidth(yes.Length) + pen.ChipWidth(no.Length) + 2f * near + wide +
            pen.Width(MfdStrings.Glass.Yes.Length + MfdStrings.Glass.No.Length, GlassType.Body);
        pen.Strip(0f, y, w, PromptH, 1f);
        x += pen.Chip(yes, x, mid, ScopeTone.Hi, false) + near;
        x += pen.Text(MfdStrings.Glass.Yes, x, mid, GlassType.Body, ScopeTone.Hi) + wide;
        x += pen.Chip(no, x, mid, ScopeTone.Hi, false) + near;
        pen.Text(MfdStrings.Glass.No, x, mid, GlassType.Body, ScopeTone.Hi);
        pen.Progress(0f, y + PromptH - 3f, w, promptFill, promptFill > 0.33f ? ScopeTone.Ink : ScopeTone.Amber);
    }

    public void Clear()
    {
        while (used > 0) Drop(used - 1);
        parkedCount = 0;
        promptOn = false;
        LeftColumn.Set(LeftBlock.Comms, 0f);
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
