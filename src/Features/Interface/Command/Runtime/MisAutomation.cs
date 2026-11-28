#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using TMPro;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Runtime
{
    public static class MisAutomation
    {
        public static Dictionary<string, object> Open(Dictionary<string, object> args)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && !DynamicMap.mapMaximized) map.Maximize();
            MfdRailKey key = null;

            string code = args != null && args.TryGetValue("code", out object given) && given != null ? given.ToString() : "MIS";
            VanillaMfdPanelId panel = code == "FAC" ? VanillaMfdPanelId.Bdf : VanillaMfdPanelId.Mis;
            foreach (MfdRailKey k in MfdRail.Keys) if (k.Entry.Code == code) key = k;
            if (key == null) return Failure("MisAutomation", "Open", "no MIS rail key");
            if (key.Screen != null && !key.Screen.isActive) key.Source.onClick.Invoke();
            AvConsole console = VanillaMfdRebuild.ConsoleForAutomation(panel);
            if (console == null) return Failure("MisAutomation", "Open", "MIS console not bound yet");
            console.SetPage((int)Number(args, "page", 0));
            console.Ticker.TickNow();
            if (panel != VanillaMfdPanelId.Mis) return new Dictionary<string, object> { ["ok"] = true, ["page"] = console.CurrentPage };
            return Read(null);
        }

        public static Dictionary<string, object> Pick(Dictionary<string, object> args) => Click(args, false);

        public static Dictionary<string, object> Act(Dictionary<string, object> args) => Click(args, true);

        private static Dictionary<string, object> Click(Dictionary<string, object> args, bool act)
        {
            bool ok = VanillaMfdRebuild.JobCardForAutomation((int)Number(args, "index", 0), act);
            VanillaMfdRebuild.ConsoleForAutomation(VanillaMfdPanelId.Mis)?.Ticker.TickNow();
            Dictionary<string, object> result = Read(null);
            result["picked"] = ok;
            return result;
        }

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            AvConsole console = VanillaMfdRebuild.ConsoleForAutomation(VanillaMfdPanelId.Mis);
            var result = new Dictionary<string, object> { ["ok"] = console != null };
            if (console == null) return result;
            result["page"] = console.CurrentPage;
            var text = new List<string>();
            foreach (TMP_Text t in console.Page(console.CurrentPage).Content.GetComponentsInChildren<TMP_Text>(false))
                if (!string.IsNullOrEmpty(t.text)) text.Add(t.text);
            string joined = string.Join("|", text);
            result["text"] = joined.Length > 1500 ? joined.Substring(0, 1500) : joined;
            MissionDashboardStatus report = default;
            bool hasReport = console.CurrentPage == 2 && ModuleServices.TryGet<IMissionDashboardView>(out var view) && view.TryRead(out report);
            result["hasGamemode"] = hasReport && !string.IsNullOrEmpty(report.Name) && joined.Contains(report.Name, StringComparison.Ordinal);
            result["hasObjective"] = hasReport && !string.IsNullOrWhiteSpace(report.Objective) && joined.Contains(report.Objective, StringComparison.Ordinal);
            return result;
        }
    }
}
#endif
