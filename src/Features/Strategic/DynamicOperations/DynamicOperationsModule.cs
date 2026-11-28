using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.DynamicOperations.Networking;
using BoscaliSummer.Features.DynamicOperations.Runtime;

namespace BoscaliSummer.Features.DynamicOperations
{
    internal sealed class DynamicOperationsModule : IModule
    {
        public ModuleMetadata Metadata { get; } = new ModuleMetadata("dynamic-operations", "Dynamic secondary operations");
        public Type[] PatchTypes => new[] { typeof(OperationJamPatch), typeof(OperationRescuePatch),
            typeof(OperationRepairPatch), typeof(OperationSupplyPatch), typeof(OperationSupplyTransferPatch) };

        public void Install(ModuleContext context)
        {
            OperationsManager manager = context.AddSceneService<OperationsManager>(51);
            OperationsNet network = context.AddComponent<OperationsNet>();
            network.Configure(manager);
            manager.Configure(context.Settings.DynamicOperations, network);
            context.AddService<ISecondaryObjectivesView>(manager);
            context.AddService<IOperationOutcomeSource>(manager);
            context.AddService<ISortieOutcomeSource>(manager);
            context.AddService<ISortieWingOrderSource>(manager);
            context.AddService<IOperationJobs>(new OperationJobs(manager));
            context.AddSceneService<ContractHud>(52).Configure(manager);
            context.AddSceneService<ContractMapHud>(53).Configure(manager);
            context.AddSceneService<OperationZoneHud>(54).Configure(manager);
            var scopeFeed = new ObjectiveScopeFeed(manager);
            scopeFeed.Register();
            context.OnTeardown(scopeFeed.Unregister);
            context.AddHostSettings(new HostSettingsTable("DYNAMIC OPERATIONS")
                .Number(1, context.Settings.DynamicOperations.RewardMultiplier, "REWARD SCALE",
                    "Scale mission money and XP for accepted contracts. Money uses the normal faction tax; XP is vanilla mission score.",
                    0.25f, v => v.ToString("0.00") + "x"));
            context.Logger.LogInfo("[Operations] 18 contract families; mod-drawn contract markers on the cockpit HUD and the tactical map plus the contract feed on the common HUD element; native rescue/repair/supply observations; acceptance required, 3 cards/2 active per faction, 24 reward units; experimental.");
        }
    }
}
