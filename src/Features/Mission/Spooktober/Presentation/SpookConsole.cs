using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Spooktober.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Spooktober.Presentation
{
    internal sealed class SpookConsole
    {
#if !PUBLIC_RELEASE
        internal static Func<float> Clock = () => Time.unscaledTime;
#else
        internal static float Clock() => Time.unscaledTime;
#endif

        private readonly AvConsole console;
        private readonly Dictionary<int, AvNote> messages = new Dictionary<int, AvNote>();
        private string line;
        private float lineUntil;
        private int messagePage;
        private int menuPage = -1;

        public SpookConsole(AvConsole console)
        {
            this.console = console;
            console.Ticker.Add(-1, AvTickRate.Slow, Tick);
        }

        public void RegisterMessage(int page, AvFlow flow, bool menu = false)
        {
            messages[page] = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });
            if (menu) menuPage = page;
            Tick();
        }

        public void Say(string text, float seconds)
        {
            line = text;
            lineUntil = Clock() + seconds;
            messagePage = console.CurrentPage;
            Tick();
        }

        private static readonly string[] Whispers =
        {
            "...is someone else on this net?",
            "Your wingman did not answer the last call.",
            "The kaiju was here first.",
            "Static on 131.0. Do not tune it.",
            "It knows which seat you fly from."
        };

        private void Tick()
        {
            float now = Clock();
            int slot = (int)(now / 7f);
            string hint = slot % 4 == 3
                ? Whispers[(slot / 4) % Whispers.Length]
                : SpookMenu.SpawnBlocked(GameAccess.IsServer())
                    ? "Only the host can summon. Your defeats still count."
                    : "Banishing ends an encounter without recording a defeat.";
            foreach (var message in messages)
                message.Value.Set(message.Key == messagePage && now < lineUntil ? line : message.Key == menuPage ? hint : "", AvState.Info);
        }
    }
}
