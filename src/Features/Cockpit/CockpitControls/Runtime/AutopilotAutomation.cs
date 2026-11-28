#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.CockpitControls.Domain;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    public static class AutopilotAutomation
    {
        private static bool Guard(out Dictionary<string, object> failure)
        {
            failure = null;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) ||
                GameManager.gameState != GameState.SinglePlayer || !GameAccess.IsServer())
                failure = Failure("AutopilotAutomation", "guard", "requires a hosted single-player nomodkit scenario");
            return failure == null;
        }

        public static Dictionary<string, object> Autoland(Dictionary<string, object> args)
        {
            if (!Guard(out Dictionary<string, object> failure)) return failure;
            if (!ModuleServices.TryGet(out IPlayerAutopilot land)) return Failure("AutopilotAutomation", "Autoland", "no landing autopilot");
            bool engage = !args.TryGetValue("engage", out object value) || Convert.ToBoolean(value);
            if (engage != land.LandingEngaged) land.ToggleLanding();
            return new Dictionary<string, object> { { "ok", true }, { "engaged", land.LandingEngaged } };
        }

        public static Dictionary<string, object> Menu(Dictionary<string, object> args)
        {
            if (!Guard(out Dictionary<string, object> failure)) return failure;
            MenuModel model;
            try { model = MenuGame.Build(); }
            catch (Exception e) { return Failure("AutopilotAutomation", "Menu", "catalog threw: " + e.Message); }

            string category = args.TryGetValue("category", out object c) && c is string cs ? cs : "view";
            string prefix = args.TryGetValue("prefix", out object p) && p is string ps ? ps : "view/msl";
            MenuCategory view = model.Category(category);
            var entries = new List<object>();
            var rows = new Dictionary<string, object>();
            if (view != null)
                foreach (MenuRow leaf in view.Rows)
                {
                    if (!leaf.Id.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var entry = new Dictionary<string, object>
                    {
                        { "id", leaf.Id },
                        { "label", leaf.Label },
                        { "enabled", !leaf.IsBlocked },
                        { "status", leaf.State ?? "" },
                    };
                    entries.Add(entry);
                    rows[leaf.Id] = entry;
                }
            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "view_found", view != null },
                { "entries", entries },
                { "rows", rows },
            };
            Debug.Log("[AutopilotAutomation] Menu: view=" + (view != null) + " msl_entries=" + entries.Count);
            return result;
        }
    }
}
#endif
