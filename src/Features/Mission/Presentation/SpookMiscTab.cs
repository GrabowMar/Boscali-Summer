using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Presentation;

internal sealed class SpookMiscTab : IMiscTab
{
    private readonly Func<bool> kaijuAvailable, gigaflyAvailable;
    private readonly ConditionalWeakTable<AvConsole, SpookConsole> consoles = new ConditionalWeakTable<AvConsole, SpookConsole>();

    public SpookMiscTab(Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable = null)
    {
        this.kaijuAvailable = kaijuAvailable ?? (() => true);
        this.gigaflyAvailable = gigaflyAvailable ?? (() => true);
    }

    public int Count => 1;
    public AvIcon Icon(int tab) => AvIcon.Skull;
    public string Label(int tab) => "Spooktober";
    public string Title(int tab) => MfdStrings.Extras.Title;
    public string Help(int tab) => "Four seasonal boss encounters and defeated record.";

    public void Build(int tab, int page, AvFlow flow, AvConsole console) =>
        SpookMenuPage.Build(page, flow, console, consoles.GetValue(console, c => new SpookConsole(c)), kaijuAvailable, gigaflyAvailable);
}

internal sealed class SpookConsole
{
    internal static float Clock() => Time.unscaledTime;

    private readonly AvConsole console;
    private readonly Dictionary<int, AvNote> messages = new Dictionary<int, AvNote>();
    private string line;
    private float lineUntil;
    private int messagePage;
    private int menuPage = -1;
    private bool tickerAdded;

    public SpookConsole(AvConsole console)
    {
        this.console = console;
    }

    public void RegisterMessage(int page, AvFlow flow, bool menu = false)
    {
        messages[page] = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });
        if (menu)
        {
            menuPage = page;
            if (!tickerAdded)
            {
                tickerAdded = true;
                console.Ticker.Add(page, AvTickRate.Slow, Tick);
            }
        }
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
        "It knows which seat you fly from.",
        "Something is buzzing under the music. Do not look up."
    };

    private void Tick()
    {
        float now = Clock();
        int slot = (int)(now / 7f);
        string hint = slot % 4 == 3
            ? Whispers[(slot / 4) % Whispers.Length]
            : SpookMenu.SpawnBlocked(GameAccess.IsServer())
                ? "Only the host can summon. Kaiju defeats count for every pilot; other encounters are solo only."
                : "Banishing ends an encounter without recording a defeat.";
        foreach (var message in messages)
            message.Value.Set(message.Key == messagePage && now < lineUntil ? line : message.Key == menuPage ? hint : "", AvState.Info);
    }
}
