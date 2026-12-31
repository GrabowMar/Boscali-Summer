using System;
using UnityEngine;
using BoscaliSummer.Features.Theater.Patches;
using BoscaliSummer.Features.Theater.Presentation;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>Installs the trench system: settings, renderer, manager and map overlay, plus the network messages and the replay for joining players.</summary>
internal sealed class TrenchesUnit : ExtensionUnit
{
    public override string UnitId => "trenches";

    public override Type[] PatchTypes => new[]
    {
        typeof(TrenchNestClientPatch),
        typeof(TrenchNestServerPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var trenchSettings = new TrenchesSettings(ctx);
        TrenchInstancedRenderer trenchVisuals = ctx.AddSceneService<TrenchInstancedRenderer>(60);
        trenchVisuals.Configure(trenchSettings);
        TrenchManager trenches = ctx.AddSceneService<TrenchManager>(61);
        trenches.Configure(trenchSettings, trenchVisuals);
        if (!Application.isBatchMode)
            ctx.AddSceneService<TrenchMapOverlay>(62).Configure(trenchSettings, trenches);
        TrenchNet trenchNet = ctx.AddRunner(new TrenchNet(), TickMask.None, NetRole.Any, resetOrder: 63);
        trenchNet.Configure(trenches);
        ctx.AddNetMessage<TrenchGeometryMessage>(TrenchNet.WriteGeometry, TrenchNet.ReadGeometry, onClient: trenchNet.ReceiveGeometry);
        ctx.AddNetMessage<TrenchStateMessage>(TrenchNet.WriteState, TrenchNet.ReadState, onClient: trenchNet.ReceiveState);
        ctx.AddNetMessage<TrenchLineRemovedMessage>(TrenchNet.WriteRemoved, TrenchNet.ReadRemoved, onClient: trenchNet.ReceiveRemoved);
        ctx.BindPeerAuth(trenchNet.OnServerAuthenticated);
        ctx.BindState(
            () => MenuReturnCleanup.Register("theater.trenches", TrenchKitAssets.Release, order: 50),
            () =>
            {
                MenuReturnCleanup.Unregister("theater.trenches");
                TrenchKitAssets.Release();
            });
    }
}
