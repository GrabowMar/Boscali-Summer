using System;

namespace BoscaliSummer.Core.State;

/// <summary>What the multiplayer session handshake knows, for Core screens. Bound by the session owner.</summary>
internal static class SessionState
{
    internal static readonly StateSlot<ISessionPort> SessionSlot = new StateSlot<ISessionPort>("Multiplayer.Session");

    /// <summary>Host: joined players whose Boscali Summer answered the handshake.</summary>
    public static int Peers { get { ISessionPort p = SessionSlot.Current; return p != null ? p.Peers : 0; } }

    /// <summary>Host: of <see cref="Peers"/>, those on another Boscali Summer version.</summary>
    public static int PeersOnOtherVersion { get { ISessionPort p = SessionSlot.Current; return p != null ? p.PeersOnOtherVersion : 0; } }

    /// <summary>Client: the host's Boscali Summer version, empty until the host answers.</summary>
    public static string HostVersion { get { ISessionPort p = SessionSlot.Current; return p != null ? (p.HostVersion ?? string.Empty) : string.Empty; } }

    /// <summary>Client: the host never answered, so it runs no or an older Boscali Summer.</summary>
    public static bool HostSilent { get { ISessionPort p = SessionSlot.Current; return p != null && p.HostSilent; } }

    /// <summary>Client: host values in force over this player's own settings.</summary>
    public static int HostValues { get { ISessionPort p = SessionSlot.Current; return p != null ? p.HostValues : 0; } }

    public static void Bind(ISessionPort port) => SessionSlot.Bind(port);

    public static void Unbind() => SessionSlot.Unbind();

    public static void ResetForScene() { }

    public static void ClearBindings() => SessionSlot.Unbind();
}
