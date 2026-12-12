using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed partial class OpsSitesPanel
{
    private readonly AvControl[,] modeButtons = new AvControl[TabCount, ActionsPerTab];
    private readonly byte[] modes = new byte[OpsDefinitions.AllActions.Count];
    private WarOpsActionId? confirmAction;
    private float confirmReady, confirmUntil;
    private int confirmZone;

    private static string OrderVerb(WarOpsActionId id) => id switch
    {
        WarOpsActionId.ReconPass => "SCAN",
        WarOpsActionId.MoverTracking => "TRACK",
        WarOpsActionId.AsatLaunch or WarOpsActionId.TungstenRod => "ARM",
        WarOpsActionId.JamRadar => "JAM",
        WarOpsActionId.CommsBlackout => "CUT",
        WarOpsActionId.AdNetDown => "BLIND",
        WarOpsActionId.WatchPost => "POST",
        WarOpsActionId.Lase => "MARK",
        WarOpsActionId.Sabotage => "RAID",
        WarOpsActionId.SmokeEmp => "COVER",
        _ => "FIRE",
    };

    private static string ModeName(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? "SWEEP" : "STILL",
        WarOpsActionId.MoverTracking => d.Mode == 0 ? "AREA" : "FOLLOW",
        WarOpsActionId.TungstenRod => d.Mode == 0 ? "HEAVY" : "STARFALL",
        WarOpsActionId.JamRadar => d.Mode == 0 ? "HOLD" : "PULSE",
        WarOpsActionId.CommsBlackout => d.Mode == 0 ? "LOCAL" : "RELAY",
        WarOpsActionId.AdNetDown => d.Mode == 0 ? "AD NET" : "BOTH",
        WarOpsActionId.WatchPost => d.Mode == 0 ? "ALL" : "MOVERS",
        WarOpsActionId.Lase => d.Mode == 0 ? "RADAR" : "MOBILE",
        WarOpsActionId.Sabotage => d.Mode == 0 ? "SITE" : "ROUTES",
        WarOpsActionId.Barrage => d.Mode == 0 ? "8 RDS" : "4 RDS",
        WarOpsActionId.SmokeEmp => d.Mode == 0 ? "WIDE" : "DENSE",
        WarOpsActionId.PrecisionStrike => d.Mode == 0 ? "AUTO" : "PIN",
        _ => "ORBIT",
    };

    private void ChangeMode(int tab, int slot)
    {
        WarOpsActionId id = TabActions[tab, slot];
        bool cancel = confirmAction == id;
        CancelArmedAndPick(cancel);
        if (!cancel)
        {
            if (id == WarOpsActionId.AsatLaunch)
            {
                Vector2 span = TheaterFrame.Resolve();
                var sites = WarState.OpsSites;
                for (int i = 0; i < sites.Count; i++)
                {
                    WarOpsSiteView sat = sites[i];
                    if (!sat.Alive || sat.Kind != WarOpsSiteKind.Satellite || sat.Side == 0 || sat.Side == WarState.LocalSide) continue;
                    if (!OpsOrbit.GroundPoint(sat.Side, WarState.GameTime, span.x, span.y, out float x, out float z))
                    {
                        OpsOrbit.TrackFor(sat.Side, OpsOrbit.PassIndex(sat.Side, WarState.GameTime) + 1,
                            span.x, span.y, out float ax, out float az, out float bx, out float bz);
                        x = (ax + bx) * 0.5f;
                        z = (az + bz) * 0.5f;
                    }
                    CommandOverlayState.MapProjection.Focus(x, z);
                    break;
                }
            }
            else modes[(int)id] ^= 1;
            AvUiSound.Play(AvUiCue.Press);
        }
        Refresh();
    }

    private Eval EvaluateDrop(in OpsActionDef def, in Ctx c)
    {
        if (def.Mode == 1 && Authority.Space < 4)
            return new Eval(Cta.Off, AvState.Inert, "AUTH", "Starfall requires Space 4");
        if (c.SpaceDenied || !FeedLinked)
            return new Eval(Cta.Off, AvState.Inert, "LINK", "Link the satellite image above");
        if (!OpsOrders.Hostile(c.Side, c.Target))
            return new Eval(Cta.Aim, AvState.Caution, "AIM", "Select an enemy sector");
        float wait = OpsOrbit.SecondsUntilOverhead(c.Side, c.GameTime, c.Span.x, c.Span.y, c.Target.X, c.Target.Z);
        if (wait != 0f)
            return new Eval(Cta.Off, AvState.Info, "WAIT", wait < 0f ? "Outside the next passes" : "Window in " + Clock(wait));
        float remaining = OpsOrbit.SecondsOverheadLeft(c.Side, c.GameTime, c.Span.x, c.Span.y, c.Target.X, c.Target.Z);
        return new Eval(Cta.Fire, AvState.Ready, "ARM", "Window open · " + Sec(remaining) + " left");
    }

    // Both steps are explicit clicks. Neither the countdown nor a map click can submit the order.
    private bool ConfirmLaunch(WarOpsActionId id)
    {
        float now = Time.unscaledTime;
        if (confirmAction == id)
        {
            if (now < confirmReady) return false;
            confirmAction = null;
            return true;
        }
        CancelArmedAndPick(false);
        confirmAction = id;
        confirmZone = selectedZoneId;
        confirmReady = now + OpsOrders.ArmSeconds;
        confirmUntil = now + 12f;
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
        return false;
    }
}
