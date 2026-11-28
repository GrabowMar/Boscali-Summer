#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Runtime
{
    public static partial class StrAutomation
    {
        private static readonly string[] PostureIds = { "posture.cautious", "posture.steady", "posture.bold" };

        public static Dictionary<string, object> Open(Dictionary<string, object> args)
        {
            StrMfdPanel panel = StrMfdPanel.Active;
            if (panel == null) return Fail("Open", "no STR panel in this scene");
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && !DynamicMap.mapMaximized) map.Maximize();
            panel.OpenForAutomation(PageOf(args));
            return Read(null);
        }

        private static int PageOf(Dictionary<string, object> args)
        {
            switch (Text(args, "page"))
            {
                case "board": return 0;
                case "status": case "sitrep": case "info": return 1;
                default: return Mathf.Clamp((int)Number(args, "tab", 0f), 0, 1);
            }
        }

        public static Dictionary<string, object> Press(Dictionary<string, object> args)
        {
            if (!InScenario("Press", out Dictionary<string, object> refusal)) return refusal;
            return PressId("Press", Text(args, "id"));
        }

        public static Dictionary<string, object> Hover(Dictionary<string, object> args) => PointAt("Hover", args, false);

        public static Dictionary<string, object> Select(Dictionary<string, object> args) => PointAt("Select", args, true);

        public static Dictionary<string, object> Verb(Dictionary<string, object> args)
        {
            if (!InScenario("Verb", out Dictionary<string, object> refusal)) return refusal;
            StrViewHub hub = StrViewHub.Active;
            if (hub == null) return Fail("Verb", "no STR hub in this scene");
            hub.TickNow();
            StrViewModel vm = hub.Current;
            int index = (int)Number(args, "index", 1f);
            string verb = Text(args, "verb") ?? "";
            string id;
            switch (verb)
            {
                case "pick": id = StrControlIds.Prop(index, "pick"); break;
                case "accept": id = StrControlIds.Sortie(index, "accept"); break;
                case "replan": id = StrControlIds.Replan; break;
                case "posture":
                    int p = args != null && args.ContainsKey("arg") ? Mathf.Clamp((int)Number(args, "arg", 0f), 0, 2) : ((int)vm.Posture + 1) % 3;
                    id = PostureIds[p];
                    break;
                case "redirect":
                    int lane = StrControlIds.RedirectLane(vm, index);
                    if (lane == 0) return Fail("Verb", "no front lane number " + index + " that the staff offers");
                    id = StrControlIds.Front(lane, "redirect");
                    break;
                default: return Fail("Verb", "unknown verb '" + verb + "'");
            }
            Dictionary<string, object> r = PressId("Verb", id);

            if (verb == "replan" && Convert.ToInt32(r["ok"]) == 1 && Convert.ToInt32(r["pressed"]) == 0) r = PressId("Verb", id);
            r["id"] = id;
            return r;
        }

        public static Dictionary<string, object> Ticket(Dictionary<string, object> args)
        {
            if (!InScenario("Ticket", out Dictionary<string, object> refusal)) return refusal;
            StrViewHub hub = StrViewHub.Active;
            if (hub == null) return Fail("Ticket", "no STR hub in this scene");
            hub.TickNow();
            StrViewModel vm = hub.Current;
            string act = Text(args, "act") ?? "accept";
            string chip = Text(args, "chip") ?? "STRIKE";
            for (int i = 0; i < vm.SortieCount; i++)
            {
                StrSortieRow row = vm.Sorties[i];
                if (row.ChipText != chip) continue;
                if (act == "accept" ? !row.Offered : !row.Active) continue;
                Dictionary<string, object> r = PressId("Ticket", StrControlIds.Sortie(i + 1, act));
                r["index"] = i + 1; r["contractId"] = row.ContractId;
                return r;
            }
            return new Dictionary<string, object> { { "ok", 0 }, { "pressed", 0 }, { "index", 0 }, { "reason", "no matching ticket" }, { "reasonLen", 18 } };
        }

        public static Dictionary<string, object> Relief(Dictionary<string, object> args)
        {
            if (!InScenario("Relief", out Dictionary<string, object> refusal)) return refusal;
            var entry = CommandSettingsScope.Current?.MapRelief3D;
            if (entry == null) return Fail("Relief", "no MapRelief3D setting");
            entry.Value = Bool(args, "on");
            return new Dictionary<string, object> { { "ok", true }, { "relief", entry.Value ? 1 : 0 } };
        }

        private static Dictionary<string, object> PressId(string hook, string id)
        {
            if (id != null && (id.StartsWith("layer.") || id.StartsWith("map.card.")))
            {
                StrMapOverlay overlay = StrMapOverlay.Active;
                if (overlay == null) return Fail(hook, "no STR overlay in this scene");
                StrViewHub.Active?.TickNow();
                overlay.RefreshNow();
                return Result(overlay.Controls.Press(id));
            }
            StrMfdPanel panel = StrMfdPanel.Active;
            if (panel == null || panel.Console == null) return Fail(hook, "no STR screen is built yet (open the map first)");

            StrViewHub.Active?.TickNow();
            panel.BindNow();
            return Result(panel.Controls.Press(id));
        }

        private static Dictionary<string, object> Result(StrControls.PressResult r) => new Dictionary<string, object>
        {
            { "ok", r.Ok ? 1 : 0 }, { "pressed", r.Act.Sent ? 1 : 0 }, { "reasonCode", (int)r.Act.Why },
            { "reason", r.Act.Text }, { "reasonLen", r.Act.Text.Length },
        };

        private static Dictionary<string, object> PointAt(string hook, Dictionary<string, object> args, bool select)
        {
            if (!InScenario(hook, out Dictionary<string, object> refusal)) return refusal;
            StrViewHub hub = StrViewHub.Active;
            if (hub == null) return Fail(hook, "no STR hub in this scene");
            hub.TickNow();
            string id = Text(args, "id");
            if (!StrControlIds.TryItem(hub.Current, id, out StrItemId item)) return Fail(hook, "no board item named '" + id + "'");
            if (select) hub.Select(item, false); else hub.Hover(item);
            StrUiState ui = hub.Ui;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "selectedKind", (int)ui.Selected.Kind }, { "selectedKey", ui.Selected.Key }, { "hoverKind", (int)ui.Hover.Kind },
            };
        }

        private static bool InScenario(string hook, out Dictionary<string, object> refusal)
        {
            refusal = null;
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"))) return true;
            refusal = Fail(hook, "requires a nomodkit scenario");
            return false;
        }

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            StrMfdPanel panel = StrMfdPanel.Active;
            var r = new Dictionary<string, object>
            {
                { "panel", new Dictionary<string, object>
                    {
                        { "present", panel != null ? 1 : 0 },
                        { "screenActive", panel != null && panel.ScreenActiveForAutomation ? 1 : 0 },
                        { "page", panel != null ? panel.PageForAutomation : -1 },
                    } },
            };
            AddHub(r);
            AddOverlay(r);
            r["ok"] = true;
            return r;
        }

        private static Dictionary<string, object> Fail(string hook, string error) => Failure("StrAutomation", hook, error);
    }
}
#endif
