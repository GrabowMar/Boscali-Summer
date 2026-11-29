#if !PUBLIC_RELEASE
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // Sim hook for the space map overlay: open OPS on the SPACE tab, select a bird, read what the map draws.
    public static class SpaceMapAutomation
    {
        public static object Step(Dictionary<string, object> args)
        {
            string verb = args != null && args.TryGetValue("do", out object d) ? d as string : "read";
            var panel = MfdPages.Find(MfdSlots.Ops) as CallsPanel;
            SpaceMapLayer layer = Object.FindObjectOfType<SpaceMapLayer>();
            SpaceDesk desk = layer != null ? layer.Desk : null;
            switch (verb)
            {
                case "open":
                    bool opened = MfdPages.Open(MfdSlots.Ops);
                    if (panel != null) panel.SelectTab(OpsTab.Space);
                    return new Dictionary<string, object> { ["opened"] = opened };
                case "bird":
                    int k = args.TryGetValue("kind", out object kv) ? System.Convert.ToInt32(kv) : 0;
                    desk?.FocusBird?.Invoke(k);
                    break;
                case "close":
                    if (panel != null) panel.SelectTab(OpsTab.Fronts);
                    break;
            }
            return new Dictionary<string, object>
            {
                ["mapUp"] = DynamicMap.mapMaximized,
                ["relief"] = ModuleServices.TryGet(out IMapProjection p) && p.IsActive,
                ["panelVisible"] = panel != null && panel.Visible,
                ["tab"] = panel != null ? panel.Tab.ToString() : "",
                ["layer"] = layer != null,
                ["rootShown"] = layer != null && layer.RootShown,
                ["marks"] = layer != null ? layer.ShownMarks : -1,
                ["deskActive"] = desk != null && desk.Active,
                ["bird"] = desk != null ? desk.Bird : -2,
                ["hostile"] = desk != null ? desk.Hostile : 0,
            };
        }
    }
}
#endif
