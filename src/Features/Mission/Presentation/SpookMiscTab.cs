using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Adds the Spooktober tab with the skull icon to the MISC screen, where the host summons the kaiju, Fallen Ace, Hell's
/// Army, Gigafly or Santa; the page itself is built elsewhere.
/// </summary>
internal sealed class SpookMiscTab : IMiscTab
{
    private readonly Func<bool> kaijuAvailable, gigaflyAvailable;

    public SpookMiscTab(Func<bool> kaijuAvailable, Func<bool> gigaflyAvailable = null)
    {
        this.kaijuAvailable = kaijuAvailable ?? (() => true);
        this.gigaflyAvailable = gigaflyAvailable ?? (() => true);
    }

    public int Count => 1;
    public AvIcon Icon(int tab) => AvIcon.Skull;
    public string Label(int tab) => "Spooktober";
    public string Title(int tab) => MfdStrings.Extras.Title;
    public string Help(int tab) => "Five seasonal encounters. Kaiju defeats count for every pilot. Other encounters are solo only.";

    public void Build(int tab, int page, AvFlow flow, AvConsole console) =>
        SpookMenuPage.Build(page, flow, console, new SpookConsole(console, page), kaijuAvailable, gigaflyAvailable);
}

internal sealed class SpookConsole
{
    internal static float Clock() => Time.unscaledTime;

    private readonly AvConsole console;
    private readonly int menuPage;
    private string line;
    private float lineUntil;

    public SpookConsole(AvConsole console, int page)
    {
        this.console = console;
        menuPage = page;
        console.PageChanged += _ => Tick();
        console.Ticker.Add(page, AvTickRate.Slow, Tick);
        Tick();
    }

    public void Say(string text, float seconds)
    {
        line = text;
        lineUntil = Clock() + seconds;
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
        if (console.CurrentPage != menuPage) return;
        float now = Clock();
        int slot = (int)(now / 7f);
        string hint = slot % 4 == 3
            ? Whispers[(slot / 4) % Whispers.Length]
            : "";
        console.Footer.Set(now < lineUntil ? line : hint, now < lineUntil ? AvState.Info : AvState.Inert);
    }
}
