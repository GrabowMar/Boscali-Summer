using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Words the landing approach for the pilot: ILS headline for gear up, fast or slow, off localizer or glideslope, and
/// notices that call glide, flare and touchdown during autoland.
/// </summary>
internal sealed class ApproachPage : ScopePageBase
{
    private static readonly char[] Scratch = new char[24];

    private ApproachScope d;
    private bool live, primed;
    private ApproachStage lastStage;
    private bool lastCautionSpeed, lastCautionIls, announced;

    private string headlineText = "";
    private int headlineKey = -1;
    private ScopeTone headlineTone = Dim;
    private bool headlineFlash;

    public override ScopePage Id => ScopePage.Approach;

    public override string Title => MfdStrings.Scope.ApproachPageTitle;

    public override string IdleWord => MfdStrings.Scope.ApproachIdleStatus;

    public override string IdleHint => MfdStrings.Scope.ApproachIdleHint;

    public override bool Poll(in ScopeEnv env)
    {
        live = ScopeBus.TryRead(out d);
        if (!live) { primed = false; announced = false; return false; }
        if (!primed)
        {
            lastStage = d.Stage;
            lastCautionIls = lastCautionSpeed = false;
        }
        else Edges(env);

        lastStage = d.Stage;
        primed = true;
        UpdateHeadline(env.Units);
        return true;
    }

    private void Edges(in ScopeEnv env)
    {
        if (!announced && d.Autoland)
        {
            announced = true;
            env.Notice?.Invoke("ils", HudTone.Info, "AUTOLAND " + (d.Pad ? d.Field ?? "PAD" : d.Runway ?? d.Field ?? "RUNWAY"), null);
        }
        if (d.Stage != lastStage && d.Autoland)
        {
            switch (d.Stage)
            {
                case ApproachStage.Glide: env.Notice?.Invoke("ils", HudTone.Info, d.Pad ? "PAD DESCENT" : "GLIDE", DistanceWord(d.DistanceM, env.Units) + (d.Pad ? " TO PAD" : " TO THRESHOLD")); break;
                case ApproachStage.Flare: env.Notice?.Invoke("ils", HudTone.Info, d.Pad ? "TOUCHDOWN" : "FLARE", null); break;
                case ApproachStage.Rollout: env.Notice?.Invoke("land", HudTone.Info, "TOUCHDOWN. ROLLOUT", d.Autoland ? "BRAKES AUTO" : null); break;
            }
        }
        bool cSpd = CautionSpeed;

        if (cSpd && !lastCautionSpeed && d.Autoland)
        {
            float dv = d.SpeedMps - d.TargetMps;
            env.Notice?.Invoke("spd", HudTone.Caution, (dv > 0f ? "FAST +" : "SLOW -") + (int)Math.Round(Math.Abs(AvUnitTable.Speed(dv, env.Units))) + ScopeStr.SpeedUnitSp(env.Units),
                dv > 0f ? (d.Airbrake ? "AIRBRAKE OUT" : "REDUCE POWER") : "ADD POWER");
        }
        lastCautionSpeed = cSpd;
        bool cIls = d.Stage <= ApproachStage.Glide && (CautionGs || CautionLoc);
        if (cIls && !lastCautionIls)
            env.Notice?.Invoke("ils", HudTone.Caution, CautionGs ? (d.GsDeg > 0f ? "GS HIGH" : "GS LOW") : (d.LocDeg < 0f ? "LOC LEFT" : "LOC RIGHT"), null);
        lastCautionIls = cIls;
    }

    private static string DistanceWord(float m, AvUnits u) => new string(Scratch, 0, AvUnitTable.DistanceReading(Scratch, 0, m, u)).ToUpperInvariant();

    private bool CautionLoc => d.HasIls && ApproachMath.LocCaution(d.LocDeg);

    private bool CautionGs => d.HasIls && ApproachMath.GsCaution(d.GsDeg);

    private bool CautionSpeed => d.Stage != ApproachStage.Rollout && d.HasTarget && ApproachMath.SpeedCaution(d.SpeedMps - d.TargetMps);

    private void UpdateHeadline(AvUnits u)
    {
        int key;
        string text = null;
        ScopeTone tone = Amber;
        bool flash = false;
        float dv = d.SpeedMps - d.TargetMps;
        if (!d.GearDown && d.Stage != ApproachStage.Rollout) { key = 1; text = MfdStrings.Scope.Gear; flash = true; }
        else if (CautionSpeed)
        {
            int v = (int)Math.Round(Math.Abs(AvUnitTable.Speed(dv, u)));
            key = 2000 + v * 2 + (dv > 0f ? 1 : 0) + (u == AvUnits.Imperial ? 1000 : 0);
            if (key != headlineKey) text = (dv > 0f ? "FAST +" : "SLOW -") + v;
            flash = true;
        }
        else if (d.Stage <= ApproachStage.Glide && CautionLoc)
        {
            int v = (int)Math.Round(Math.Abs(d.LocDeg) * 10f);
            key = 20000 + v + (d.LocDeg < 0f ? 1000 : 0);
            if (key != headlineKey) text = (d.LocDeg < 0f ? "LOC L " : "LOC R ") + (v / 10) + "." + (v % 10);
        }
        else if (d.Stage <= ApproachStage.Glide && CautionGs)
        {
            int v = (int)Math.Round(d.GsDeg * 10f);
            key = 30000 + v;
            if (key != headlineKey) text = "GS " + (v < 0 ? "-" : "+") + (Math.Abs(v) / 10) + "." + (Math.Abs(v) % 10);
        }
        else { key = 4 + (int)d.Stage * 2 + (d.Pad ? 1 : 0); text = ApproachWords.Of(d.Stage, d.Pad); tone = Dim; }
        if (key != headlineKey) { headlineKey = key; headlineText = text; }
        headlineTone = tone;
        headlineFlash = flash;
    }

    public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;
}
