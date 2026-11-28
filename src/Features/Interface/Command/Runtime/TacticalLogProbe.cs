using System;
using System.Collections.Generic;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime
{
#if !PUBLIC_RELEASE

    public static class TacticalLogProbe
    {
        private static bool InSimRun => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));
        private static float locatedX = float.NaN, locatedZ = float.NaN;

        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("TacticalLogProbe", "Step", "requires a nomodkit scenario run");
            string action = Text(args, "action") ?? "read";
            if (action == "kill")
            {
                if (!(Arg(args, "unitUnit") is Unit unit) || unit == null) return Failure("TacticalLogProbe", "kill", "no such unit");

                PersistentID by = GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) && player?.Aircraft != null
                    ? player.Aircraft.persistentID : PersistentID.None;
                foreach (UnitPart part in unit.GetComponentsInChildren<UnitPart>()) part.TakeDamage(0f, 0f, 1f, 0f, 100000f, by);
                bool wrecked = unit.disabled;
                if (!wrecked) unit.ReportKilled();
                return new Dictionary<string, object> { { "ok", true }, { "wrecked", wrecked } };
            }

            if (action == "add") TacticalLog.Add(Text(args, "category") ?? TacticalLogEntry.News, Text(args, "text") ?? "");
            if (!ModuleServices.TryGet(out ITacticalLog log)) return Failure("TacticalLogProbe", action, "no game log");
            var reply = new Dictionary<string, object> { { "ok", true }, { "lines", log.Entries.Count } };
            foreach (string category in TacticalLogEntry.Categories) reply[category] = 0;
            int placed = 0;
            TacticalLogEntry first = null;
            foreach (TacticalLogEntry entry in log.Entries)
            {
                reply[entry.Category] = (int)reply[entry.Category] + 1;
                if (!entry.HasPlace) continue;
                placed++;
                if (first == null) first = entry;
            }
            reply["placed"] = placed;
            reply["newest"] = log.Entries.Count > 0 ? log.Entries[0].Category + " " + log.Entries[0].Text : "";
            reply["offset"] = float.IsNaN(locatedX) ? -1f : MapFocus.CentreOffset(locatedX, locatedZ);
            reply["evnHeight"] = BoscaliSummer.Ui.Fui.AvConsole.Find("EVN")?.Root.rect.height ?? -1f;
            reply["fieldLog"] = MfdFieldLog.Shown;
            reply["fieldLogText"] = MfdFieldLog.BodyText ?? "";
            if (action != "locate") return reply;

            if (first == null) return Failure("TacticalLogProbe", "locate", "no line with a place");
            reply["flew"] = ModuleServices.TryGet(out IMapProjection map) && map.Focus(first.X, first.Z);
            reply["located"] = first.Category + " " + first.Text;
            locatedX = first.X;
            locatedZ = first.Z;
            return reply;
        }
    }
#endif
}
