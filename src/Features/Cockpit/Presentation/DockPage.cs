using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Words aerial refuelling at a Skywell tanker: headline for capture, too fast or off centre, notices for closing too fast
/// and funnel edge, plus the cone and unit maths of the DOCK route card.
/// </summary>
internal sealed class DockPage : ScopePageBase
{
    internal static readonly string[] Words = { MfdStrings.Hud.DockCue, MfdStrings.Hud.DockCapture, MfdStrings.Hud.DockEngage, MfdStrings.Hud.DockTransfer, MfdStrings.Hud.DockServed };

    private DockScope d;
    private bool live, primed;
    private AvUnits units;
    private DockPhase lastPhase;
    private bool lastFast, lastEdge;

    private string headlineText = "";
    private int headlineKey = -1;
    private ScopeTone headlineTone = Dim;
    private bool headlineFlash;

    public override ScopePage Id => ScopePage.Dock;

    public override string Title => MfdStrings.Scope.Dock;

    public override string IdleWord => MfdStrings.Scope.DockIdleStatus;

    public override string IdleHint => MfdStrings.Scope.DockIdleHint;

    private bool TooFast => TooFastOf(d);

    private float Cone => ConeOf(d);

    internal static bool TooFastOf(in DockScope s) => s.Phase < DockPhase.Transfer && DockMath.TooFast(s.ClosureMps, s.MaxClosingMps, s.RangeM) && s.RangeM <= DockMath.RibbonM;

    internal static float ConeOf(in DockScope s) => s.ServiceZone ? s.CaptureM : DockMath.ConeM(s.RangeM);

    internal static bool OutOfFunnel(in DockScope s)
    {
        bool near = s.RangeM <= DockMath.RibbonM;
        return s.ServiceZone ? !s.ZoneReady && near : near && s.RangeM > 0f && !DockMath.Inside(DockMath.ErrM(s.RelX, s.RelY), ConeOf(s));
    }

    internal static float ClosureIn(float mps, AvUnits u) => u == AvUnits.Imperial ? mps * 1.94384f : mps;

    internal static string ClosureUnitOf(AvUnits u) => u == AvUnits.Imperial ? MfdStrings.Scope.Kt : MfdStrings.Scope.MS;

    internal static int LengthIn(float m, AvUnits u) => (int)Math.Round(AvUnitTable.Altitude(m, u));

    internal static string LengthUnitOf(AvUnits u) => u == AvUnits.Imperial ? MfdStrings.Scope.Ft : MfdStrings.Scope.M;

    private float Err => DockMath.ErrM(d.RelX, d.RelY);

    private bool Near => d.RangeM <= DockMath.RibbonM;

    private bool Bad => OutOfFunnel(d);

    private bool Edge => Near && DockMath.NearEdge(Err, Cone, d.RangeM);

    public override bool Poll(in ScopeEnv env)
    {
        units = env.Units;
        live = ScopeBus.TryRead(out d);
        if (!live) { primed = false; return false; }
        if (!primed)
        {
            lastPhase = d.Phase;
            lastFast = lastEdge = false;
        }
        else Edges(env);
        primed = true;
        UpdateHeadline();
        return true;
    }

    private void Edges(in ScopeEnv env)
    {
        if (d.Phase != lastPhase)
        {
            if (d.Phase == DockPhase.Engage && lastPhase < DockPhase.Engage) env.Notice?.Invoke("skywell", HudTone.Info, d.ServiceZone ? MfdStrings.Hud.ServiceZoneHold : MfdStrings.Hud.EngagedHoldBrake, null);
            lastPhase = d.Phase;
        }
        bool fast = TooFast;
        if (fast && !lastFast)
            env.Notice?.Invoke("skywell", HudTone.Caution, MfdStrings.Hud.DockClosureAft((int)Math.Round(Closure(d.ClosureMps)), ClosureUnit().Trim()),
                MfdStrings.Hud.DockMaxSpeed((int)Math.Round(Closure(d.MaxClosingMps))));
        lastFast = fast;
        bool edge = d.Phase < DockPhase.Engage && (Edge || Bad);
        if (edge && !lastEdge)
            env.Notice?.Invoke("skywell", HudTone.Caution, (d.ServiceZone ? MfdStrings.Hud.ServiceZonePrefix : MfdStrings.Hud.NearFunnelEdgePrefix) + (d.RelX < 0f ? MfdStrings.Hud.RightPrefix : MfdStrings.Hud.LeftPrefix) + Len(Math.Abs(d.RelX)) + LenUnit(), null);
        lastEdge = edge;
    }

    private float Closure(float mps) => ClosureIn(mps, units);

    private string ClosureUnit() => units == AvUnits.Imperial ? " KT" : " M/S";

    private int Len(float m) => LengthIn(m, units);

    private string LenUnit() => units == AvUnits.Imperial ? " FT" : " M";

    private void UpdateHeadline()
    {
        int key;
        string text;
        ScopeTone tone = Dim;
        bool flash = false;
        if (TooFast) { key = 1; text = MfdStrings.Scope.TooFast; tone = Amber; flash = true; }
        else if (Bad) { key = 2; text = MfdStrings.Scope.OffCentre; tone = Amber; }
        else { key = 10 + (int)d.Phase; text = Words[(int)d.Phase]; }
        if (key != headlineKey || (text != null && text != headlineText)) { headlineKey = key; headlineText = text ?? headlineText; }
        headlineTone = tone;
        headlineFlash = flash;
    }

    public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;
}
