using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the STRIKE page that follows support strikes, satellite passes and cyber attacks: countdown headline, DANGER
/// CLOSE notice, the DNGR lamp and the special forces gauge.
/// </summary>
internal sealed partial class StrikePage : ScopePageBase
{
    private const int Remembered = 8;

    private struct Memo
    {
        public int Id;
        public bool Close;
    }

    private StrikeScope d;
    private bool live, strip, moving, danger;
    private float now;
    private readonly Memo[] memos = new Memo[Remembered];
    private int memoNext;
    private string headlineText;
    private int headlineKey = -1;
    private ScopeTone headlineTone;
    private bool headlineFlash;

    public override ScopePage Id => ScopePage.Strike;

    public override string Title => MfdStrings.Scope.StrikePageTitle;

    public override string IdleWord => MfdStrings.Scope.StrikeIdleStatus;

    public override string IdleHint => MfdStrings.Scope.StrikeIdleHint;

    // A full repaint costs over a millisecond: only a round in the air needs more than the countdown's own pace.
    public override bool Fast => live && moving;

    public override bool HasStrip => strip;

    public override bool Poll(in ScopeEnv env)
    {
        now = env.Now;
        if (!ScopeBus.TryRead(out d)) { Forget(); return false; }

        live = d.SatOpen || d.CyberLive;
        for (int i = 0; i < d.TrackCount; i++) live |= StrikeMath.Live(d.Tracks[i]);
        for (int i = 0; i < d.PerkCount; i++) live |= d.Perks[i].State == PerkPhase.Armed;
        if (!live) { Forget(); return false; }
        strip = d.PerkCount > 0;
        danger = moving = false;
        for (int i = 0; i < d.TrackCount; i++)
        {
            danger |= StrikeMath.Close(d.Tracks[i]);
            moving |= StrikeMath.Moving(d.Tracks[i]);
        }

        Edges(env);
        ReadHeadline();
        return true;
    }

    public override bool Lamp(string legend, out LampState state, out bool flash, out string text)
    {
        state = LampState.Caution;
        flash = true;
        text = MfdStrings.Scope.Dngr;
        if (live && danger && legend == "MSL") return true;
        state = LampState.Dark;
        flash = false;
        text = null;
        return false;
    }

    private void Forget()
    {
        live = strip = moving = danger = false;
        Array.Clear(memos, 0, memos.Length);
    }

    private ref Memo MemoOf(int id)
    {
        for (int i = 0; i < Remembered; i++) if (memos[i].Id == id) return ref memos[i];
        int at = memoNext;
        memoNext = (memoNext + 1) % Remembered;
        memos[at] = new Memo { Id = id };
        return ref memos[at];
    }

    private void Edges(in ScopeEnv env)
    {
        for (int i = 0; i < d.TrackCount; i++)
        {
            StrikeTrack t = d.Tracks[i];
            ref Memo m = ref MemoOf(t.Id);
            if (!StrikeMath.InFlight(t)) m.Close = false; // the same guns may fire again
            else if (StrikeMath.Close(t) && t.Eta <= 15f && !m.Close)
            {
                m.Close = true;
                env.Notice?.Invoke("ops", HudTone.Warning, "DANGER CLOSE. " + OpsScopeWords.Short(t.Kind) + " IMPACT T-" + (int)Math.Ceiling(t.Eta) + "S",
                    ScopeStr.Distance("", t.RangeM, env.Units, 12).ToString());
            }
        }
    }

    private void ReadHeadline()
    {
        int soon = StrikeMath.Soonest(d.Tracks, d.TrackCount), key;
        ScopeTone tone = Hi;
        bool flash = false;
        string text = null;
        int impact = -1, effect = -1;
        for (int i = 0; i < d.TrackCount; i++)
        {
            StrikePhase ph = StrikeMath.Phase(d.Tracks[i]);
            if (ph == StrikePhase.Impact && impact < 0) impact = i;
            if (ph == StrikePhase.Effect && effect < 0) effect = i;
        }

        if (soon >= 0)
        {
            StrikeTrack t = d.Tracks[soon];
            int n = (int)Math.Ceiling(t.Eta);
            key = 2000000 + (int)t.Kind * 1000 + n;
            if (key != headlineKey) text = ScopeStr.Cat(OpsScopeWords.Short(t.Kind) + " ", n, MfdStrings.Scope.S).ToString();
            bool close = StrikeMath.Close(t);
            tone = close ? Amber : Hi;
            flash = close && n <= 4;
        }
        else if (impact >= 0) { key = 3000000; text = MfdStrings.Scope.Impact; }
        else if (effect >= 0)
        {
            StrikeTrack t = d.Tracks[effect];
            int n = (int)Math.Ceiling(Math.Max(0f, t.Linger + t.Eta));
            key = 4000000 + (int)t.Kind * 1000 + n;
            if (key != headlineKey) text = ScopeStr.Cat(OpsScopeWords.Short(t.Kind) + " ", n, MfdStrings.Scope.S).ToString();
        }
        else if (d.SatOpen)
        {
            int n = (int)Math.Ceiling(d.SatLeft);
            key = 5000000 + n;
            if (key != headlineKey) text = ScopeStr.Cat(MfdStrings.Scope.SatellitePrefix, n, MfdStrings.Scope.S).ToString();
            tone = StrikeMath.SatLate(d.SatLeft) ? Amber : Hi;
        }
        else if (d.CyberLive)
        {
            int n = (int)Math.Ceiling(d.CyberLeft);
            key = 6000000 + n;
            if (key != headlineKey) text = ScopeStr.Cat(MfdStrings.Scope.CyberPrefix, n, MfdStrings.Scope.S).ToString();
            tone = d.CyberEta <= 0f && d.CyberLeft < StrikeMath.CyberLateS ? Amber : Hi;
        }
        else
        {
            key = 9000000;
            text = MfdStrings.Scope.Active;
            for (int i = 0; i < d.PerkCount; i++) if (d.Perks[i].State == PerkPhase.Armed) { key += i + 1; text = key == headlineKey ? null : MfdStrings.Scope.ActiveFormat(d.Perks[i].Name); break; }
        }

        headlineText = text ?? headlineText;
        headlineKey = key;
        headlineTone = tone;
        headlineFlash = flash;
    }

    public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;

    public override string OwnedGauge => strip ? "perk" : null;

    public override int Gauges(GaugeSpec[] into)
    {
        if (!live) return 0;
        int n = 0;
        if (d.HasSof)
            into[n++] = new GaugeSpec
            {
                Id = "sof", Label = MfdStrings.Scope.Sof, Kind = GaugeKind.Ring, Value = d.SofTotal > 0f ? 1f - d.SofLeft / d.SofTotal : 0f, Inner = ScopeStr.Int((int)Math.Ceiling(d.SofLeft)), Text = d.SofName, Sub = d.SofMission, Tone = Ink,
            };
        return n;
    }
}
