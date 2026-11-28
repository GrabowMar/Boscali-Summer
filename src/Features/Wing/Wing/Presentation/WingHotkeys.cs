using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal sealed class WingHotkeys : IWingService
    {
        public string Name => "Hotkeys";

        private HotasBinding[] bindings;
        private bool[] bound;
        private string[] parsed;
        private bool anyBound, reported;

        public void Activate()
        {
        }

        public void Deactivate()
        {
            WingCallLadder.Close();
            WingChordInput.Release();
        }

        public void FixedTick(float dt)
        {
        }

        public void Tick(float dt)
        {
            WingConfig s = WingSettings.Instance;

            bool paused = GameplayUI.GameIsPaused;
            bool typing = WingChordInput.Typing;
            WingChordInput.Tick(s, typing || paused);
            if (paused) return;

            if (typing)
            {
                TickHotas(s);
                return;
            }
            if (Down(s.KeyCallWingman)) WingCommands.Call(1);
            if (Down(s.KeyFormUp)) WingCommands.FormUp();
            if (Down(s.KeyNextShape)) WingCommands.NextShape();
            if (Down(s.KeyNextSpacing)) WingCommands.CycleSpacing();
            if (Down(s.KeyDismiss)) WingCommands.Dismiss();

            if (Down(s.KeyBuddyAttack)) WingCommands.BuddyAttack();
            if (Down(s.KeyNextField)) WingCommands.NextField();
            if (Down(s.KeyMoveAhead)) WingCommands.MoveAhead();
            if (Down(s.KeyWmc)) WmcPanel.Instance?.Open();
            TickHotas(s);
        }

        private static bool Down(ConfigEntry<KeyboardShortcut> key) =>
            key.Value.MainKey != UnityEngine.KeyCode.None && key.Value.IsDown();

        private void TickHotas(WingConfig s)
        {
            Parse(s);
            if (!anyBound && !s.HotasLogButtons.Value) return;
            if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return;
            var joysticks = Rewired.ReInput.controllers.Joysticks;
            if (joysticks == null || joysticks.Count == 0) return;
            for (int j = 0; j < joysticks.Count; j++)
            {
                Rewired.Joystick stick = joysticks[j];
                if (stick == null) continue;
                if (s.HotasLogButtons.Value)
                    for (int b = 0; b < stick.buttonCount; b++)
                        if (stick.GetButtonDown(b)) WingLog.Logger.LogInfo($"[Hotas] {stick.name}: button {b + 1}");
                if (!anyBound) continue;
                for (int i = 0; i < bindings.Length; i++)
                {
                    if (!bound[i] || bindings[i].Button > stick.buttonCount || !bindings[i].Matches(stick.name)) continue;
                    if (stick.GetButtonDown(bindings[i].Button - 1)) Run(WingConfig.HotasCommands[i]);
                }
            }
        }

        private void Parse(WingConfig s)
        {
            int n = s.Hotas.Length;
            if (bindings == null)
            {
                bindings = new HotasBinding[n];
                bound = new bool[n];
                parsed = new string[n];
            }
            for (int i = 0; i < n; i++)
            {
                string text = s.Hotas[i].Value.Value;
                if (ReferenceEquals(text, parsed[i]) || text == parsed[i]) continue;
                parsed[i] = text;
                bound[i] = HotasBinding.TryParse(text, out bindings[i]);
                if (!bound[i] && !HotasBinding.IsUnbound(text))
                    WingLog.Logger.LogWarning($"[Hotas] {s.Hotas[i].Key} = \"{text}\" is not <device>:<button>; ignored");
                reported = false;
            }
            if (reported) return;
            reported = true;
            anyBound = false;
            for (int i = 0; i < n; i++) anyBound |= bound[i];
        }

        private static void Run(string command)
        {
            switch (command)
            {
                case "CallWingman": WingCommands.Call(1); break;
                case "FormUp": WingCommands.FormUp(); break;
                case "NextShape": WingCommands.NextShape(); break;
                case "NextSpacing": WingCommands.CycleSpacing(); break;
                case "Dismiss": WingCommands.Dismiss(); break;
                case "Engage": WingCommands.Engage(); break;
                case "Disengage": WingCommands.Disengage(); break;
                case "AttackTarget": WingCommands.AttackTarget(); break;
                case "Splash": WingCommands.Splash(); break;
                case "ClearMySix": WingCommands.ClearMySix(); break;
                case "BogeyDope": WingCommands.BogeyDope(); break;
                case "Rtb": WingCommands.Rtb(); break;
                case "OrbitHere": WingCommands.OrbitHere(); break;
                case "GoHigh": WingCommands.Stack(WingCommands.GoHighMetres, "Going high"); break;
                case "GoLow": WingCommands.Stack(WingCommands.GoLowMetres, "Going low"); break;
                case "Level": WingCommands.Stack(0f, "Level with you"); break;
                case "ApOff": WingCommands.Autopilot(AutopilotCommand.Off); break;
                default: throw new InvalidOperationException("unknown HOTAS command " + command);
            }
        }
    }
}
