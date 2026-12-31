using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Wires up wing settings, saved pilots, enemy ace hunts and skill unlocks, and puts pilot careers and skill picks into
/// battle saves; the AI wingmen slice needs its services first.
/// </summary>
internal sealed class WingSquadAndProgressionUnit : ExtensionUnit
{
    private static readonly Type[] Patches =
    {
        typeof(SquadDamagePatch),
        typeof(SquadPilotDeathPatch),
        typeof(AircraftEngineMapPatch),
        typeof(HeatFocusPatch),
    };

    public override string UnitId => "wing-squad-progression";
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        var settings = new WingSettings(ctx);
        ctx.AddService(settings);
        WingLog.Init(ctx.Logger);
        WingSavedPilots.Me = settings.PilotProfile;
        WingNet.Init(ctx);
        WingData.Load();
        ctx.BindState(
            () => EmblemMarks.Source = () => AssetStore.Bytes("BoscaliSummer.Progression.emblem-art.bin"),
            () =>
            {
                EmblemMarks.Source = null;
                EmblemMarks.Reset();
                WingSavedPilots.Reset();
                WingPilotRoster.Reset();
                PilotPortrait.Reset();
                WmcStanceFiles.Reset();
                WingLoadoutTemplates.Reset();
                WingLoadoutCatalog.Reset();
                WingLedger.Reset();
                WingAdoption.Reset();
                WingRequisition.Reset();
                WingAcks.Feed.Clear();
                WingToast.Clear();
                EmblemRenderer.Clear();
                IconFactory.Clear();
                WingMarkerBadge.ReleaseMaterial();
                WingUi.Clear();
                WmcMapInput.ClearActive();
                WingData.Reset();
                WingNet.Release();
                WingLog.Release();
                settings.Release();
            });

        // Squad runtime & hooks
        SquadManager squad = ctx.AddRunner(new SquadManager(), TickMask.Frame, resetOrder: 44);
        ctx.AddService(squad);
        SquadNet squadNet = ctx.AddComponent<SquadNet>();
        squad.Configure(settings, squadNet);
        ctx.BindState(squad.ReleaseInstance);
        squadNet.Configure(squad, ctx);
        ctx.BindState(
            () => UnitReportKilledPatch.AfterReport += SquadKillPatch.RecordKill,
            () => UnitReportKilledPatch.AfterReport -= SquadKillPatch.RecordKill);
        var scopeGauge = new AceScopeGauge(squad);
        ctx.BindState(scopeGauge.Register, scopeGauge.Unregister);

        // Progression runtime & hooks
        ProgressionManager progression = ctx.AddRunner(new ProgressionManager(), TickMask.Frame, resetOrder: 45);
        ctx.AddService(progression);
        ProgressionNet progNet = ctx.AddComponent<ProgressionNet>();
        ctx.AddService(progNet);
        progNet.Configure(progression, ctx);
        progression.Configure(settings, ctx.Logger, progNet, squad);
        ctx.BindState(progression.ReleaseInstance);
        progression.ConfigureBypass(ctx.Registry.Diagnostics.BypassRequirements);
        ctx.BindState(BattleSaves.Register("progression",
            () => progression.IsActive ? JObject.FromObject(progression.SavePicks()) : null,
            saved => { if (progression.IsActive) progression.LoadPicks(saved.ToObject<Dictionary<ulong, uint>>()); }));
        ctx.BindState(BattleSaves.Register("squad",
            () => MissionProfile.AllowsModule("squad") ? squad.SaveCareers() : null,
            saved => { if (MissionProfile.AllowsModule("squad")) { squad.LoadCareers(saved); progression.KeepPicks(); } }));
    }
}
