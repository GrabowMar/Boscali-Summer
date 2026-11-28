using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Comms.Configuration;
using BoscaliSummer.Features.Comms.Domain;
using BoscaliSummer.Features.Comms.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Comms.Presentation
{
    internal sealed partial class CommsMfdPanel : MfdPage, ICommsPlot
    {
        private const float NoticeSeconds = 6f;
        private const float PlotWantedFor = 0.5f;

        private readonly CommsSettings settings;
        private readonly CommsManager comms;
        private AvChip[] chips;
        private bool viewOpen;
        private float plotWantedUntil;

        public CommsMfdPanel(CommsSettings config, CommsManager manager)
            : base(MfdSlots.Comms, "COMMS", "BoscaliComms.Screen", true, MfdMount.Host | MfdMount.Wrap | MfdMount.NoClamp)
        {
            Rail = new MfdRailInfo("COMMS", AvIcon.Headset, MfdRailGroup.Map, 0);
            settings = config;
            comms = manager;
        }

        public override bool Enabled => settings.Enabled.Value;
        protected override float RefreshInterval => 0.2f;

        protected override void Clear()
        {
            chips = null;
            if (viewOpen) AvInput.Deselect();
            viewOpen = false;
            if (comms != null) comms.PanelOpen = false;
            ResetLog();
        }

        protected override void Tick() => SetViewOpen(Visible || Time.unscaledTime < plotWantedUntil);

        private void SetViewOpen(bool open)
        {
            comms.PanelOpen = open;
            if (viewOpen == open) return;
            viewOpen = open;

            if (!open) AvInput.Deselect();
        }

        protected override void Compose(AvConsole console)
        {
            chips = console.Chips(2);
            BindAudienceChip();
            AvFlow page = console.Page(0);
            BuildCallsPage(page);
            BuildNetPage(page);
            console.Orders(0, "Calls go to your team; 'here' calls also ping your aircraft. Mute hides a player on your screen only.");
        }

        bool ICommsPlot.On => settings.Enabled.Value;

        AvPart[] ICommsPlot.Build(AvFlow page) => BuildMapPage(page);

        void ICommsPlot.Refresh()
        {
            plotWantedUntil = Time.unscaledTime + PlotWantedFor;
            RefreshMap();
        }

        bool ICommsPlot.ShowOnMap
        {
            get => settings.ShowOnMap.Value;
            set => settings.ShowOnMap.Value = value;
        }

        public override void Refresh()
        {
            AvConsole console = Console;
            if (console == null) return;
            CommsClientState state = comms.State;
            float now = Time.unscaledTime;

            bool online = comms.Online;
            string connText = comms.HostSilent ? "HOST SILENT"
                : !online ? "NO LINK"
                : comms.IsHost ? "LINK UP · HOSTING" : "LINK UP";
            chips[0].Set(connText, !online || comms.HostSilent ? AvState.Caution : AvState.Info);
            chips[1].Set(comms.Channel == CommsChannel.Team ? "NET TEAM · CHANGE" : "NET ALL · CHANGE",
                comms.Channel == CommsChannel.Team ? AvState.Ready : AvState.Caution);
            RefreshLog();

            string alert = comms.HostSilent
                ? "HOST NOT ANSWERING \u00b7 NEEDS BOSCALI SUMMER"
                : state.Notice != null && state.NoticeIsError && now - state.NoticeAt < NoticeSeconds ? state.Notice : null;
            string prompt = comms.Tool != CommsTool.None ? comms.Prompt(comms.Tool) : null;
            string ambient = state.Notice != null && !state.NoticeIsError && now - state.NoticeAt < NoticeSeconds
                ? state.Notice
                : "";
            if (alert != null) console.Footer.Set(alert, AvState.Caution);
            else if (prompt != null) console.Footer.Set(prompt, AvState.Info);
            else console.Footer.Set(ambient, AvState.Inert);
        }

        private void BindAudienceChip()
        {
            Image hit = AvLay.Solid(chips[1].Rect, "Change audience", Color.clear);
            AvLay.Fill(hit.rectTransform);
            AvHit.On(hit).Click = _ => { comms.ToggleChannel(); RefreshSoon(); };
            AvHelpTip.Attach(hit.gameObject,
                "Change audience on any COM page. TEAM reaches your side; ALL reaches both sides for one post, then returns to TEAM. The host can disable ALL.");
        }

        private static string ToolName(CommsTool tool)
        {
            switch (tool)
            {
                case CommsTool.None: return "MAP FREE";
                case CommsTool.Label: return "TEXT";
                default: return tool.ToString().ToUpperInvariant();
            }
        }

        private static string KeyName(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.LeftShift: return "L-SHIFT";
                case KeyCode.RightShift: return "R-SHIFT";
                case KeyCode.LeftControl: return "L-CTRL";
                case KeyCode.LeftAlt: return "L-ALT";
                case KeyCode.Mouse2: return "MIDDLE MOUSE";
                case KeyCode.Mouse3: return "MOUSE 4";
                case KeyCode.Mouse4: return "MOUSE 5";
                default: return key.ToString().ToUpperInvariant();
            }
        }

        private static AvControl[] ButtonGrid(AvFlow page, AvControl.Spec[] specs, int columns, string[] helps = null)
        {
            var built = new AvControl[specs.Length];
            for (int row = 0; row * columns < specs.Length; row++)
            {
                int count = Mathf.Min(columns, specs.Length - row * columns);
                var rowSpecs = new AvControl.Spec[count];
                Array.Copy(specs, row * columns, rowSpecs, 0, count);
                AvButtons line = page.Buttons(rowSpecs);
                for (int c = 0; c < count; c++)
                {
                    int index = row * columns + c;
                    built[index] = line.Controls[c];
                    if (helps != null && index < helps.Length) built[index].Help = helps[index];
                }
            }
            return built;
        }

        private static void Tip(AvField field, string help) => AvHelpTip.Attach(field.Rect.gameObject, help);
    }
}
