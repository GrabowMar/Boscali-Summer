using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Draws the INFO block (clock, autopilot mode, wind, cloud, rain, turbulence) and calls aircraft trouble: tank fire,
/// flameout, fuel leak, bingo, joker, winchester, empty countermeasures.
/// </summary>
internal sealed class SystemsPage : ScopePageBase
{
    private const float FlashSeconds = 2f;

    private SystemsScope d;
    private bool ready, primed, abnormal;
    private float now;
    private SystemsHeadline headline = SystemsHeadline.Nominal;
    private string headlineText = MfdStrings.Scope.Nominal;
    private int headlineKey = -1;
    private float headlineAt = float.NegativeInfinity;
    private DamageState prev;
    private bool prevBingo, prevJoker;
    private ArmsState prevArms;
    // Tag of each countermeasure station that still had rounds, else null.
    private readonly string[] cmLoaded = new string[HudCm.MaxStations];
    private int gaugeKey = -1;
    private string gaugeText, gaugeSub;

    private float gaugeAt = float.NegativeInfinity;
    private bool gaugeLive;

    public override ScopePage Id => ScopePage.Systems;

    public override string Title => MfdStrings.Scope.SystemsPageTitle;

    public override bool Ready => ready;

    public override bool Fast => false;

    public override bool Poll(in ScopeEnv env)
    {
        now = env.Now;
        ready = ScopeBus.TryRead(out d) && d.Fuel.Valid;
        if (!ready) { primed = false; abnormal = gaugeLive = false; gaugeAt = float.NegativeInfinity; return false; }
        gaugeLive = SystemsMath.GaugeLive(d.G, now, ref gaugeAt);

        SystemsHeadline h = SystemsMath.Headline(d.Damage, d.Fuel);
        int key = (int)h * 1000 + (h == SystemsHeadline.Structure ? SystemsMath.Percent(d.Damage.DetachedRatio) : 0);
        if (key != headlineKey)
        {
            headlineKey = key;
            headline = h;
            headlineText = SystemsMath.HeadlineText(h, d.Damage);
            if (primed) headlineAt = now;
        }

        if (primed) Edges(env);
        prev = d.Damage;
        prevBingo = d.Fuel.Bingo;
        prevJoker = d.Fuel.Joker;
        prevArms = d.Arms;
        for (int i = 0; i < cmLoaded.Length; i++)
            cmLoaded[i] = i < d.CmCount && !d.Cm[i].Chargeable && d.Cm[i].Ammo > 0 ? d.Cm[i].Tag : null;
        primed = true;

        abnormal = h != SystemsHeadline.Nominal;
        return abnormal;
    }

    private void Edges(in ScopeEnv env)
    {
        DamageState c = d.Damage;
        if ((c.Flags & DamageFlags.Fire) != 0 && (prev.Flags & DamageFlags.Fire) == 0)
            env.Notice?.Invoke("fire", HudTone.Warning, SideWord(c.Fire) + " TANK FIRE", null);
        if (c.EnginesOut > prev.EnginesOut)
        {
            env.Notice?.Invoke("dmg", HudTone.Warning, "ENGINE FLAMEOUT", c.Engines > 1 ? (c.Engines - c.EnginesOut) + " OF " + c.Engines + " RUNNING" : null);
        }
        if ((c.Flags & DamageFlags.FuelLeak) != 0 && (prev.Flags & DamageFlags.FuelLeak) == 0)
            env.Notice?.Invoke("dmg", HudTone.Caution, SideWord(c.Leak) + " TANK FUEL LEAK", null);
        if (d.Fuel.Bingo && !prevBingo)
            env.Notice?.Invoke("fuel", HudTone.Caution, HudCalls.WithMinutes("BINGO", d.Fuel.EnduranceS), HudCalls.Home(d.Fuel.Field, d.Fuel.FieldM, env.Units));
        else if (d.Fuel.Joker && !prevJoker && !d.Fuel.Bingo)
            env.Notice?.Invoke("fuel", HudTone.Caution, "JOKER " + SystemsMath.Percent(d.Fuel.Level) + "%", null);
        if (prevArms == ArmsState.Armed && d.Arms == ArmsState.Empty)
            env.Notice?.Invoke("arms", HudTone.Caution, "WINCHESTER - WEAPONS EMPTY", HudCalls.Home(d.Fuel.Field, d.Fuel.FieldM, env.Units));
        for (int i = 0; i < d.CmCount; i++)
            if (cmLoaded[i] != null && cmLoaded[i] == d.Cm[i].Tag && d.Cm[i].Ammo <= 0)
                env.Notice?.Invoke("cm", HudTone.Caution, HudCalls.CountermeasureOut(cmLoaded[i]), null);
    }

    private static string SideWord(byte mask) => (mask & (byte)ZoneSide.Left) != 0 ? MfdStrings.Scope.Left : (mask & (byte)ZoneSide.Right) != 0 ? MfdStrings.Scope.Right : MfdStrings.Scope.Centre;

    public override ScopeHeadline Headline()
    {
        if (!ready) return default;
        ScopeTone tone = SystemsMath.HeadlineTone(headline, d.Damage);
        bool fresh = now < headlineAt + FlashSeconds;
        return new ScopeHeadline { Text = headlineText, Tone = tone, Flash = tone == Red && (headline == SystemsHeadline.Fire || headline == SystemsHeadline.Bingo) || tone != Dim && fresh };
    }

    public override int Gauges(GaugeSpec[] into)
    {
        if (!ready || !gaugeLive || d.GLimit <= 1f) return 0;
        int key = (int)Math.Round(d.G * 10f) * 1000 + (int)d.GLimit;
        if (key != gaugeKey)
        {
            gaugeKey = key;
            gaugeText = ScopeStr.Cat("", d.G, 1, null).ToString();
            gaugeSub = "LIM " + (int)d.GLimit;
        }
        float share = Math.Max(0f, d.G) / d.GLimit;
        into[0] = new GaugeSpec { Id = "g", Label = MfdStrings.Scope.G, Kind = GaugeKind.Arc, Value = share, Text = gaugeText, Sub = gaugeSub, Tone = share >= 0.8f ? Amber : Ink };
        return 1;
    }

    public override void Paint(ScopeCanvas g, in PagePaint p) => PaintInfo(g, new BoardRect(0f, 0f, ScopeLayout.InfoW, ScopeLayout.BarH), p.Now, p.Units);

    public void PaintInfo(ScopeCanvas g, in BoardRect r, float t, AvUnits units)
    {
        if (!ready) return;
        now = t;
        float x = r.X, y = r.Y, right = x + r.W, r1 = y + ScopeLayout.R1, r2 = y + ScopeLayout.R2, r3 = y + ScopeLayout.R3, tx = x + 22f;
        if (g.Furniture) g.Text(MfdStrings.Scope.Info, x, y + ScopeLayout.ShelfY, Dim, HudType.Label, bold: true);

        float cx = x + 8f;
        float tod = d.TodH;
        float timeEnd = tx;
        if (float.IsNaN(tod)) timeEnd += g.Text("--:--", tx, r1, Dim, HudType.Value);
        else
        {
            int h = (int)tod, m = (int)((tod - h) * 60f);
            g.Ring(cx, r1, 6f, Faint);
            ScopeCanvas.Polar((h % 12 + m / 60f) * 30f, 3.5f, out float hx, out float hy);
            ScopeCanvas.Polar(m * 6f, 5f, out float mx, out float my);
            g.Line(cx, r1, cx + hx, r1 + hy, Ink);
            g.Line(cx, r1, cx + mx, r1 + my, Ink);
            timeEnd += g.Text(ScopeStr.Cat(h < 10 ? "0" : "", h, m < 10 ? ":0" : ":", m, null), tx, r1, Ink, HudType.Value);
        }
        if (d.ClockS >= 0f && d.ClockS < int.MaxValue)
        {
            string ap = CockpitState.Autopilot.Available && CockpitState.Autopilot.Engaged ? CockpitState.Autopilot.Status : null;
            if (!string.IsNullOrEmpty(ap))
            {
                if (right - ScopeCanvas.TextW(ap) >= timeEnd + 6f)
                    g.Text(ap, right, r1, Hi, HudType.Label, ScopeAlign.Right, true);
            }
            // Default drops the elapsed time and the temperature: neither changes a decision.
            else if (!HudLooks.Default)
            {
                ReadOnlySpan<char> elapsed = ScopeStr.Elapsed((int)d.ClockS);
                if (right - ScopeCanvas.TextW(elapsed) >= timeEnd + 6f)
                    g.Text(elapsed, right, r1, Ink, HudType.Label, ScopeAlign.Right);
            }
        }

        if (!d.HasWind) g.Text("--", tx, r2, Dim, HudType.Label);
        else if (d.WindMps < 3f) g.Text(MfdStrings.Scope.Calm, tx, r2, Dim, HudType.Label);
        else
        {
            float a = d.WindFromDeg + 180f - d.HeadingDeg;
            g.Ring(cx, r2, 8f, Faint);
            g.Line(cx, r2 - 10f, cx, r2 - 7f, Dim);
            ScopeCanvas.Polar(a, 6f, out float hx, out float hy);
            ScopeCanvas.Polar(a + 180f, 6f, out float bx, out float by);
            g.Arrow(cx + bx, r2 + by, cx + hx, r2 + hy, Ink, 1f, 1f, 4f);
            int dir = SystemsMath.WindFromDegrees(d.WindFromDeg);
            float end = tx + g.Text(ScopeStr.Cat(dir < 10 ? "00" : dir < 100 ? "0" : "", dir, "/", (int)Math.Round(AvUnitTable.Speed(d.WindMps, units)), null), tx, r2, Ink, HudType.Label);
            end += 4f + g.Text(ScopeStr.SpeedUnit(units), end + 4f, r2, Dim, HudType.Label);
            if (d.GustMps >= 5f)
            {
                ReadOnlySpan<char> gust = ScopeStr.Cat(MfdStrings.Scope.G, (int)Math.Round(AvUnitTable.Speed(d.WindMps + d.GustMps, units)));
                if (right - ScopeCanvas.TextW(gust, HudType.Label) >= end + 6f) g.Text(gust, right, r2, Ink, HudType.Label, ScopeAlign.Right);
            }
        }

        float skyEnd = tx;
        if (!d.HasCloud) skyEnd += g.Text("--", tx, r3, Dim, HudType.Label);
        else
        {
            float cover = d.InCloud ? 1f : d.Cover < 0.1f ? 0f : d.Cover < 0.3f ? 0.25f : d.Cover < 0.6f ? 0.5f : d.Cover < 0.9f ? 0.75f : 1f;
            ScopeTone skyTone = d.InCloud ? Hi : Ink;
            g.Ring(cx, r3, 6f, skyTone);
            if (cover > 0f) g.Arc(cx, r3, 3f, 0f, cover * 360f - 0.01f, skyTone, 1f, 6f);
            if (d.InCloud) skyEnd += g.Text(MfdStrings.Scope.Imc, tx, r3, Hi, HudType.Label, ScopeAlign.Left, true);
            else if (cover <= 0f) skyEnd += g.Text(MfdStrings.Scope.Clr, tx, r3, Dim, HudType.Label);
            else
            {
                bool ft = units == AvUnits.Imperial;
                int baseH = (int)Math.Round(AvUnitTable.Altitude(d.CloudBaseM, units) / 100f) * 100;
                skyEnd += g.Text(ScopeStr.Cat("", baseH, ft ? MfdStrings.Scope.Ft : MfdStrings.Scope.M), tx, r3, Ink, HudType.Label);
            }
            if (d.Rain01 >= 0.15f)
            {
                int streaks = d.Rain01 >= 0.6f ? 3 : 2;
                for (int k = 0; k < streaks; k++) g.Line(skyEnd + 6f + k * 4f, r3 - 4f, skyEnd + 3f + k * 4f, r3 + 4f, Ink);
                skyEnd += 6f + streaks * 4f;
            }
        }
        if (d.HasWind)
        {
            if (d.Turb01 >= 0.5f)
            {
                if (right - ScopeCanvas.TextW(MfdStrings.Scope.Turb, HudType.Label) >= skyEnd + 6f) g.Text(MfdStrings.Scope.Turb, right, r3, Amber, HudType.Label, ScopeAlign.Right, true);
            }
            else if (!HudLooks.Default)
            {
                bool ft = units == AvUnits.Imperial;
                int tc = (int)Math.Round(ft ? d.TempC * 1.8f + 32f : d.TempC);
                ReadOnlySpan<char> temp = ScopeStr.Cat(tc >= 0 ? "+" : "", tc, ft ? MfdStrings.Scope.FahrenheitUnit : MfdStrings.Scope.CelsiusUnit);
                float left = right - ScopeCanvas.TextW(temp, HudType.Label);
                if (left - 9f >= skyEnd + 6f)
                {
                    g.Text(temp, right, r3, Ink, HudType.Label, ScopeAlign.Right);
                    g.Line(left - 5f, r3 - 6f, left - 5f, r3 + 2f, Dim);
                    g.Ring(left - 5f, r3 + 4f, 2f, Dim);
                }
                else if (left >= skyEnd + 6f) g.Text(temp, right, r3, Ink, HudType.Label, ScopeAlign.Right);
            }
        }
    }
}
