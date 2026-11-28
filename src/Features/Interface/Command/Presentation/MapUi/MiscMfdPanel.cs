using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed class MiscMfdPanel : MfdPage
    {
        private IMiscTabs builtTabs;
        private ISetExtras builtExtras;

        public MiscMfdPanel() : base(MfdSlots.Misc, "EXTRAS", "BoscaliMisc.Screen", false, MfdMount.Host)
        {
            Rail = new MfdRailInfo("EXTRAS", AvIcon.Stack2, MfdRailGroup.System, 999);
        }

        protected override float RefreshInterval => 0f;

        protected override void Clear()
        {
            builtTabs = null;
            builtExtras = null;
        }

        protected override void Poll()
        {
            ModuleServices.TryGet(out IMiscTabs added);
            ModuleServices.TryGet(out ISetExtras extras);
            if (Screen != null && (added != builtTabs || extras != builtExtras)) Reset();
        }

        protected override RectTransform Build(RectTransform host, float height)
        {
            ModuleServices.TryGet(out ISetExtras extras);
            ModuleServices.TryGet(out IMiscTabs added);
            builtTabs = added;
            builtExtras = extras;
            var tabs = new List<(AvIcon icon, string label)>();
            for (int i = 0; added != null && i < added.Count; i++) tabs.Add((added.Icon(i), added.Label(i)));
            int extra = -1;
            if (extras != null)
            {
                extra = tabs.Count;
                tabs.Add((AvIcon.Skull, extras.ExtraTabLabel));
            }

            AvConsole c = AvConsole.Build(host, Code, Title, Math.Max(1, tabs.Count), AvTokens.PanelWidth, height);
            if (tabs.Count > 0) c.Chips(1)[0].Set("CHEATING · THESE ACTIONS ALTER THE MISSION", AvState.Caution);
            AvTabBar bar = tabs.Count > 1 ? c.Tabs(tabs.ToArray()) : null;

            if (added != null)
            {
                for (int i = 0; i < added.Count; i++)
                    added.Build(i, i, c.Page(i), c);
            }
            if (extras != null) extras.BuildExtraPage(extra, c.Page(extra), c);

            if (bar != null)
            {
                AvControl[] tabControls = bar.Rect.GetComponentsInChildren<AvControl>(true);
                for (int i = 0; i < tabControls.Length && i < tabs.Count; i++)
                {
                    tabControls[i].Bracket = 0f;
                    tabControls[i].Help = i == extra
                        ? "Three boss encounters and your personal defeat records."
                        : added?.Help(i);
                }
            }
            if (tabs.Count == 0)
            {
                AvFlow flow = c.Page(0);
                flow.Add(new AvNote(flow.Content, "No extra tools or incident files are enabled for this session."));
            }

            c.Finish();
            return null;
        }
    }
}
