using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Ui;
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
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation.Wmc;


namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingChordInput
    {
        private static readonly KeyCode[] letterCodes = BuildLetterCodes();
        private static string hotasText;
        private static HotasBinding hotas;
        private static bool hotasBound;

        public static bool Held { get; private set; }

        public static void Release() => Held = false;

        public static bool Typing => WmcNameField.Typing || InputFieldChecker.InsideInputField || MapTool.Typing();

        public static void Tick(WingConfig s, bool typing)
        {
            bool held = !typing && (KeyHeld(s) || HotasHeld(s));
            if (!held)
            {
                if (Held)
                {
                    Held = false;
                    WingCallLadder.Close();
                }
                return;
            }
            Held = true;
            KeyCode wingKey = s.KeyWing.Value.MainKey;
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                if (WingCallLadder.Open) WingCallLadder.Close();
                else WingCallLadder.Begin();
                return;
            }
            for (int d = 0; d <= 9; d++)
            {
                if (!Input.GetKeyDown(KeyCode.Alpha0 + d) && !Input.GetKeyDown(KeyCode.Keypad0 + d)) continue;
                Chord c = ChordResolver.Resolve(true, typing, WingCallLadder.Open, (char)('0' + d));
                if (c.Kind == ChordKind.Ladder) WingCallLadder.Press(c.Index);
                else if (c.Kind == ChordKind.Stance) WingCallLadder.RunStance(c.Index);
            }
            string keys = ChordResolver.OrderKeys;
            for (int i = 0; i < keys.Length; i++)
            {
                if (letterCodes[i] == wingKey || !Input.GetKeyDown(letterCodes[i])) continue;
                Chord c = ChordResolver.Resolve(true, typing, WingCallLadder.Open, keys[i]);
                if (c.Kind == ChordKind.Order) WingCallLadder.RunOrderKey(c.Index);
            }
        }

        private static bool KeyHeld(WingConfig s) => s.KeyWing.Value.MainKey != KeyCode.None && s.KeyWing.Value.IsPressed();

        private static bool HotasHeld(WingConfig s)
        {
            string text = s.HotasWingKey.Value;
            if (text != hotasText)
            {
                hotasText = text;
                hotasBound = HotasBinding.TryParse(text, out hotas);
            }
            if (!hotasBound || !Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
            var sticks = Rewired.ReInput.controllers.Joysticks;
            if (sticks == null) return false;
            for (int j = 0; j < sticks.Count; j++)
            {
                Rewired.Joystick stick = sticks[j];
                if (stick != null && hotas.Button <= stick.buttonCount && hotas.Matches(stick.name) && stick.GetButton(hotas.Button - 1)) return true;
            }
            return false;
        }

        private static KeyCode[] BuildLetterCodes()
        {
            string keys = ChordResolver.OrderKeys;
            var codes = new KeyCode[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                codes[i] = keys[i] == ',' ? KeyCode.Comma : KeyCode.A + (keys[i] - 'A');
            return codes;
        }
    }
}
