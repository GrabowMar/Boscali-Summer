namespace BoscaliSummer.Features.Comms.Domain
{
    internal enum CommsTone : byte
    {
        Info = 0,
        Friendly = 1,
        Caution = 2,
        Danger = 3,
        Fun = 4,
    }

    internal enum CommsChannel : byte
    {
        Team = 0,
        All = 1,
    }

    internal readonly struct PingKind
    {
        public PingKind(string code, string phrase, string glyph, CommsTone tone, bool ring)
        {
            Code = code;
            Phrase = phrase;
            Glyph = glyph;
            Tone = tone;
            Ring = ring;
        }

        public readonly string Code;
        public readonly string Phrase;
        public readonly string Glyph;
        public readonly CommsTone Tone;

        public readonly bool Ring;
    }

    internal readonly struct PenInk
    {
        public PenInk(string name, byte r, byte g, byte b)
        {
            Name = name;
            R = r;
            G = g;
            B = b;
        }

        public readonly string Name;
        public readonly byte R;
        public readonly byte G;
        public readonly byte B;
    }

    internal readonly struct BrevityCall
    {
        public BrevityCall(string code, string meaning, CommsTone tone, int pingAtSelf = -1)
        {
            Code = code;
            Meaning = meaning;
            Tone = tone;
            PingAtSelf = pingAtSelf;
        }

        public readonly string Code;
        public readonly string Meaning;
        public readonly CommsTone Tone;

        public readonly int PingAtSelf;

        public bool MarksPosition => PingAtSelf >= 0;
    }

    internal static class CommsCatalog
    {
        public const int PingAttack = 3;
        public const int PingRally = 5;
        public const int PingHelp = 6;
        public const int PingSpike = 7;

        public static readonly PingKind[] Pings =
        {
            new PingKind("MARK", "LOOK HERE", "mark", CommsTone.Info, false),
            new PingKind("ENEMY", "ENEMY SPOTTED", "enemy", CommsTone.Danger, false),
            new PingKind("SAM", "SAM THREAT", "sam", CommsTone.Danger, true),
            new PingKind("ATTACK", "ATTACK HERE", "attack", CommsTone.Caution, false),
            new PingKind("DEFEND", "DEFEND HERE", "defend", CommsTone.Friendly, true),
            new PingKind("RALLY", "RALLY HERE", "rally", CommsTone.Friendly, false),

            new PingKind("HELP", "NEEDS SUPPORT", "help", CommsTone.Caution, true),
            new PingKind("SPIKE", "SPIKED", "spike", CommsTone.Danger, false),
        };

        public const int PalettePings = 6;

        public static readonly PenInk[] Pens =
        {
            new PenInk("WHITE", 240, 244, 246),
            new PenInk("CYAN", 70, 214, 255),
            new PenInk("YELLOW", 255, 214, 64),
            new PenInk("RED", 255, 84, 72),
            new PenInk("GREEN", 96, 236, 128),
            new PenInk("PINK", 255, 110, 214),
        };

        public static readonly float[] PenWidths = { 1.1f, 1.9f, 3.2f };

        public static readonly string[] PenWidthNames = { "THIN", "MED", "THICK" };

        public static readonly BrevityCall[] Calls =
        {
            new BrevityCall("ON MY WAY", "Moving to support.", CommsTone.Friendly, PingRally),
            new BrevityCall("NEED SUPPORT", "Requesting help at my position.", CommsTone.Caution, PingHelp),
            new BrevityCall("ENGAGING", "Engaging targets near my position.", CommsTone.Caution, PingAttack),
            new BrevityCall("SPIKE", "Being tracked by enemy radar.", CommsTone.Danger, PingSpike),
            new BrevityCall("WINCHESTER", "Out of weapons.", CommsTone.Info),
            new BrevityCall("BINGO FUEL", "Fuel low, heading home soon.", CommsTone.Caution),
            new BrevityCall("RTB", "Returning to base.", CommsTone.Info),
            new BrevityCall("SPLASH ONE", "Target destroyed.", CommsTone.Friendly),
            new BrevityCall("COPY", "Understood.", CommsTone.Info),
            new BrevityCall("NEGATIVE", "No / unable.", CommsTone.Info),
            new BrevityCall("THANKS", "Thanks for the help.", CommsTone.Fun),
            new BrevityCall("GG", "Good game.", CommsTone.Fun),
        };

        public static bool ValidPing(int index) => index >= 0 && index < Pings.Length;
        public static bool ValidPen(int index) => index >= 0 && index < Pens.Length;
        public static bool ValidWidth(int index) => index >= 0 && index < PenWidths.Length;
        public static bool ValidCall(int index) => index >= 0 && index < Calls.Length;
    }
}
