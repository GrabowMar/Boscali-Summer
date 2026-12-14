using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Core.State;

internal static class RadioState
{
    private static Func<bool> deckAvailable;
    private static Func<bool> deckPlaying;
    private static Func<string> deckTitle;
    private static Action deckTogglePlayback;
    private static Action deckNext;
    private static Action deckPrevious;

    private static Func<bool> receiverAvailable;
    private static Func<bool> receiverOn;
    private static Func<string> receiverStation;
    private static Action receiverToggle;
    private static Action<int> receiverSeek;
    private static Action stopAll;

    private static Func<bool> militaryChatterOn;
    private static Action toggleMilitaryChatter;
    private static Func<int> stationCount;
    private static Func<int, string> stationName;
    private static Action<int> selectStation;

    public static bool Available => deckAvailable != null || receiverAvailable != null || militaryChatterOn != null || stationCount != null;
    public static bool DeckAvailable => deckAvailable != null && deckAvailable();
    public static bool DeckPlaying => deckPlaying != null && deckPlaying();
    public static string DeckTitle => deckTitle != null ? deckTitle() : string.Empty;
    public static void DeckTogglePlayback() => deckTogglePlayback?.Invoke();
    public static void DeckNext() => deckNext?.Invoke();
    public static void DeckPrevious() => deckPrevious?.Invoke();

    public static bool ReceiverAvailable => receiverAvailable != null && receiverAvailable();
    public static bool ReceiverOn => receiverOn != null && receiverOn();
    public static string ReceiverStation => receiverStation != null ? receiverStation() : string.Empty;
    public static void ReceiverToggle() => receiverToggle?.Invoke();
    public static void ReceiverSeek(int direction) => receiverSeek?.Invoke(direction);
    public static void StopAll() => stopAll?.Invoke();

    public static bool MilitaryChatterOn => militaryChatterOn != null && militaryChatterOn();
    public static void ToggleMilitaryChatter() => toggleMilitaryChatter?.Invoke();
    public static int StationCount => stationCount != null ? stationCount() : 0;
    public static string StationName(int index) => stationName != null ? stationName(index) : string.Empty;
    public static void SelectStation(int index) => selectStation?.Invoke(index);

    public static void BindRemote(
        Func<bool> onDeckAvailable,
        Func<bool> onDeckPlaying,
        Func<string> onDeckTitle,
        Action onDeckToggle,
        Action onDeckNext,
        Action onDeckPrevious,
        Func<bool> onReceiverAvailable,
        Func<bool> onReceiverOn,
        Func<string> onReceiverStation,
        Action onReceiverToggle,
        Action<int> onReceiverSeek,
        Action onStopAll)
    {
        deckAvailable = onDeckAvailable;
        deckPlaying = onDeckPlaying;
        deckTitle = onDeckTitle;
        deckTogglePlayback = onDeckToggle;
        deckNext = onDeckNext;
        deckPrevious = onDeckPrevious;
        receiverAvailable = onReceiverAvailable;
        receiverOn = onReceiverOn;
        receiverStation = onReceiverStation;
        receiverToggle = onReceiverToggle;
        receiverSeek = onReceiverSeek;
        stopAll = onStopAll;
    }

    public static void UnbindRemote()
    {
        deckAvailable = deckPlaying = receiverAvailable = receiverOn = null;
        deckTitle = receiverStation = null;
        deckTogglePlayback = deckNext = deckPrevious = receiverToggle = stopAll = null;
        receiverSeek = null;
        UnbindExtended();
    }

    public static void BindExtended(
        Func<bool> onMilitaryChatterOn,
        Action onToggleMilitaryChatter,
        Func<int> onStationCount,
        Func<int, string> onStationName,
        Action<int> onSelectStation)
    {
        militaryChatterOn = onMilitaryChatterOn;
        toggleMilitaryChatter = onToggleMilitaryChatter;
        stationCount = onStationCount;
        stationName = onStationName;
        selectStation = onSelectStation;
    }

    public static void UnbindExtended()
    {
        militaryChatterOn = null;
        toggleMilitaryChatter = null;
        stationCount = null;
        stationName = null;
        selectStation = null;
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        UnbindRemote();
        ChatterBus.Unbind();
    }
}

internal static class ChatterBus
{
    internal interface IHost
    {
        bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts);
        bool Say(ChatterSpeaker speaker, string key, string text, ChatterPriority priority = ChatterPriority.Status);
        bool Ask(ChatterSpeaker speaker, string evt, string key, Action yes, Action no = null, params (string Name, string Value)[] facts);
        bool Scripted(in ChatterAired line);
        void EndScripted();
        ChatterSpeaker Station(ChatterNet net, string callsign);
        ChatterSpeaker NearTower(Vector3 at);
        void Chime();
        ChatterDirector Director { get; }
        float Now { get; }
    }

    private static IHost host;

    public static bool Active => host != null;
    public static ChatterDirector Director => host?.Director;
    public static float Now => host != null ? host.Now : 0f;

    public static void Bind(IHost impl) => host = impl;
    public static void Unbind() => host = null;

    public static bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts) =>
        host != null && host.Raise(evt, speaker, key, facts);

    public static bool Say(ChatterSpeaker speaker, string key, string text, ChatterPriority priority = ChatterPriority.Status) =>
        host != null && host.Say(speaker, key, text, priority);

    public static bool Ask(ChatterSpeaker speaker, string evt, string key, Action yes, Action no = null, params (string Name, string Value)[] facts) =>
        host != null && host.Ask(speaker, evt, key, yes, no, facts);

    public static bool Scripted(in ChatterAired line) => host != null && host.Scripted(in line);
    public static void EndScripted() => host?.EndScripted();
    public static ChatterSpeaker Station(ChatterNet net, string callsign) => host?.Station(net, callsign);
    public static ChatterSpeaker NearTower(Vector3 at) => host?.NearTower(at);
    public static void Chime() => host?.Chime();

    public static void SetCondition(string name)
    {
        if (!string.IsNullOrEmpty(name)) Director?.Conditions.Add(name);
    }

    public static void ClearCondition(string name)
    {
        if (!string.IsNullOrEmpty(name)) Director?.Conditions.Remove(name);
    }

    public static void Hold(float seconds) => Director?.Hold(Now, seconds);
}
