using System;

namespace BoscaliSummer.Core.State;

/// <summary>What the multiplayer session handshake knows, for Core screens. Bound by the session owner.</summary>
internal static class SessionState
{
    private static Func<int> peers;
    private static Func<int> peersOnOtherVersion;
    private static Func<string> hostVersion;
    private static Func<bool> hostSilent;
    private static Func<int> hostValues;

    /// <summary>Host: joined players whose Boscali Summer answered the handshake.</summary>
    public static int Peers => peers != null ? peers() : 0;

    /// <summary>Host: of <see cref="Peers"/>, those on another Boscali Summer version.</summary>
    public static int PeersOnOtherVersion => peersOnOtherVersion != null ? peersOnOtherVersion() : 0;

    /// <summary>Client: the host's Boscali Summer version, empty until the host answers.</summary>
    public static string HostVersion => hostVersion != null ? hostVersion() ?? string.Empty : string.Empty;

    /// <summary>Client: the host never answered, so it runs no or an older Boscali Summer.</summary>
    public static bool HostSilent => hostSilent != null && hostSilent();

    /// <summary>Client: host values in force over this player's own settings.</summary>
    public static int HostValues => hostValues != null ? hostValues() : 0;

    public static void Bind(Func<int> onPeers, Func<int> onPeersOnOtherVersion, Func<string> onHostVersion,
        Func<bool> onHostSilent, Func<int> onHostValues)
    {
        peers = onPeers;
        peersOnOtherVersion = onPeersOnOtherVersion;
        hostVersion = onHostVersion;
        hostSilent = onHostSilent;
        hostValues = onHostValues;
    }

    public static void Unbind() => Bind(null, null, null, null, null);

    public static void ResetForScene() { }

    public static void ClearBindings() => Unbind();
}
