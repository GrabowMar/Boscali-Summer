using System;

namespace BoscaliSummer.Features.Comms.Domain
{
    internal enum CommsOp : byte
    {
        Place = 0,

        Erase = 1,

        ClearMine = 2,

        ClearAll = 3,

        Call = 4,

        PollCreate = 5,
        PollVote = 6,
        PollClose = 7,
        Roll = 8,
        RpsChallenge = 9,
        RpsAccept = 10,
        HuntStart = 11,
        HuntGuess = 12,

        Sync = 13,

        RpsCancel = 14,
    }

    internal struct CommsIntent
    {
        public CommsOp Op;
        public CommsChannel Channel;

        public byte Kind;

        public byte Style;

        public byte Size;

        public uint Target;

        public int[] Points;

        public string Text;
        public string[] Items;
    }

    internal enum CommsEvent : byte
    {
        Item = 0,

        Remove = 1,

        Reset = 2,

        Feed = 3,

        Poll = 4,

        Rps = 5,

        Hunt = 6,

        Scores = 7,

        Notice = 8,
    }

    internal struct CommsEnvelope
    {
        public CommsEvent Event;
        public uint Id;
        public ulong Author;
        public string AuthorName;
        public int Faction;
        public CommsChannel Channel;
        public byte Kind;
        public byte Style;
        public byte Size;

        public byte Flags;

        public float Ttl;

        public int[] Points;
        public string Text;
        public string[] Items;
        public int[] Values;
        public ulong[] Players;
        public uint[] Ids;
    }

    internal static class CommsFlags
    {
        public const byte Self = 8;

        public const byte Snapshot = 16;

        public const byte Replay = 32;

        public const byte Retry = 64;
    }

    internal enum CommsFeedKind : byte
    {
        Call = 0,
        Roll = 1,
        Poll = 2,
        Duel = 3,
        Hunt = 4,
        System = 5,
    }

    internal enum CommsRoute : byte
    {
        Faction = 0,

        All = 1,

        One = 2,
    }

    internal struct CommsOutbound
    {
        public CommsRoute Route;
        public int Faction;
        public ulong Player;
        public CommsEnvelope Envelope;

        public static CommsOutbound For(CommsChannel channel, int faction, CommsEnvelope envelope) =>
            new CommsOutbound
            {
                Route = channel == CommsChannel.All ? CommsRoute.All : CommsRoute.Faction,
                Faction = faction,
                Envelope = envelope,
            };

        public static CommsOutbound To(ulong player, CommsEnvelope envelope) =>
            new CommsOutbound { Route = CommsRoute.One, Player = player, Envelope = envelope };

        public static CommsOutbound Everyone(CommsEnvelope envelope) =>
            new CommsOutbound { Route = CommsRoute.All, Envelope = envelope };

        public bool Reaches(ulong player, int faction)
        {
            switch (Route)
            {
                case CommsRoute.All: return true;
                case CommsRoute.One: return player == Player;
                default: return faction == Faction;
            }
        }
    }

    internal struct CommsSender
    {
        public ulong Id;
        public string Name;
        public int Faction;

        public bool Moderator;
    }

    internal struct CommsRules
    {
        public float PingSeconds;
        public float StickerSeconds;
        public float DrawingSeconds;
        public bool AllowAllChannel;
        public bool AllowDrawing;

        public static CommsRules Default => new CommsRules
        {
            PingSeconds = 60f,
            StickerSeconds = 900f,
            DrawingSeconds = 1200f,
            AllowAllChannel = true,
            AllowDrawing = true,
        };

        public float LifetimeOf(CommsItemKind kind)
        {
            switch (kind)
            {
                case CommsItemKind.Ping: return Math.Max(5f, PingSeconds);
                case CommsItemKind.Stroke: return Math.Max(10f, DrawingSeconds);
                default: return Math.Max(10f, StickerSeconds);
            }
        }
    }
}
