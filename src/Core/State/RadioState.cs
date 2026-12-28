using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Core.State;

/// <summary>Radial menu access to the music deck, radio receiver and military chatter switch, and holder of the slot behind which ChatterBus speaks.</summary>
internal static class RadioState
{
    internal static readonly StateSlot<ChatterBus.IHost> RadioSlot = new StateSlot<ChatterBus.IHost>("Radio.Chatter");
    internal static readonly StateSlot<IRadioRemotePort> RemoteSlot = new StateSlot<IRadioRemotePort>("Radio.Remote");
    internal static readonly StateSlot<IRadioExtendedPort> ExtendedSlot = new StateSlot<IRadioExtendedPort>("Radio.Extended");

    public static bool Available => RemoteSlot.Available || ExtendedSlot.Available;
    public static bool DeckAvailable { get { IRadioRemotePort p = RemoteSlot.Current; return p != null && p.DeckAvailable; } }
    public static bool DeckPlaying { get { IRadioRemotePort p = RemoteSlot.Current; return p != null && p.DeckPlaying; } }
    public static string DeckTitle { get { IRadioRemotePort p = RemoteSlot.Current; return p != null ? p.DeckTitle : string.Empty; } }
    public static void DeckTogglePlayback() { IRadioRemotePort p = RemoteSlot.Current; if (p != null) p.DeckTogglePlayback(); }
    public static void DeckNext() { IRadioRemotePort p = RemoteSlot.Current; if (p != null) p.DeckNext(); }
    public static void DeckPrevious() { IRadioRemotePort p = RemoteSlot.Current; if (p != null) p.DeckPrevious(); }

    public static bool ReceiverAvailable { get { IRadioRemotePort p = RemoteSlot.Current; return p != null && p.ReceiverAvailable; } }
    public static bool ReceiverOn { get { IRadioRemotePort p = RemoteSlot.Current; return p != null && p.ReceiverOn; } }
    public static string ReceiverStation { get { IRadioRemotePort p = RemoteSlot.Current; return p != null ? p.ReceiverStation : string.Empty; } }
    public static void ReceiverToggle() { IRadioRemotePort p = RemoteSlot.Current; if (p != null) p.ReceiverToggle(); }
    public static void ReceiverSeek(int direction) { IRadioRemotePort p = RemoteSlot.Current; if (p != null) p.ReceiverSeek(direction); }

    public static bool MilitaryChatterOn { get { IRadioExtendedPort p = ExtendedSlot.Current; return p != null && p.MilitaryChatterOn; } }
    public static void ToggleMilitaryChatter() { IRadioExtendedPort p = ExtendedSlot.Current; if (p != null) p.ToggleMilitaryChatter(); }

    public static void Bind(ChatterBus.IHost handler) => RadioSlot.Bind(handler);
    public static void Unbind() => RadioSlot.Unbind();

    public static void BindRemote(IRadioRemotePort port) => RemoteSlot.Bind(port);

    public static void UnbindRemote() => RemoteSlot.Unbind();

    public static void UnbindExtended() => ExtendedSlot.Unbind();

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        UnbindRemote();
        UnbindExtended();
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

    public static bool Active => RadioState.RadioSlot.Available;
    public static ChatterDirector Director { get { IHost h = RadioState.RadioSlot.Current; return h != null ? h.Director : null; } }
    public static float Now { get { IHost h = RadioState.RadioSlot.Current; return h != null ? h.Now : 0f; } }

    public static void Bind(IHost impl) => RadioState.RadioSlot.Bind(impl);
    public static void Unbind() => RadioState.RadioSlot.Unbind();

    public static bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts)
    {
        IHost h = RadioState.RadioSlot.Current;
        return h != null && h.Raise(evt, speaker, key, facts);
    }

    public static bool Say(ChatterSpeaker speaker, string key, string text, ChatterPriority priority = ChatterPriority.Status)
    {
        IHost h = RadioState.RadioSlot.Current;
        return h != null && h.Say(speaker, key, text, priority);
    }

    public static bool Ask(ChatterSpeaker speaker, string evt, string key, Action yes, Action no = null, params (string Name, string Value)[] facts)
    {
        IHost h = RadioState.RadioSlot.Current;
        return h != null && h.Ask(speaker, evt, key, yes, no, facts);
    }

    public static bool Scripted(in ChatterAired line) { IHost h = RadioState.RadioSlot.Current; return h != null && h.Scripted(in line); }
    public static void EndScripted() { IHost h = RadioState.RadioSlot.Current; if (h != null) h.EndScripted(); }
    public static ChatterSpeaker Station(ChatterNet net, string callsign) { IHost h = RadioState.RadioSlot.Current; return h != null ? h.Station(net, callsign) : null; }
    public static ChatterSpeaker NearTower(Vector3 at) { IHost h = RadioState.RadioSlot.Current; return h != null ? h.NearTower(at) : null; }
    public static void Chime() { IHost h = RadioState.RadioSlot.Current; if (h != null) h.Chime(); }
}
