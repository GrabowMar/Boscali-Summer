namespace BoscaliSummer.Core.Chatter
{
    internal enum ChatterNet : byte { Wing, Awacs, Tower, Command, Enemy, Allied }

    internal enum ChatterChannel : byte { Awacs, Ground, Naval, Command, Tower, Wing, Allied, Enemy }

    internal static class ChatterChannels
    {
        public static ChatterChannel Of(ChatterNet net, string character, string evt)
        {
            switch (net)
            {
                case ChatterNet.Awacs: return ChatterChannel.Awacs;
                case ChatterNet.Tower: return ChatterChannel.Tower;
                case ChatterNet.Wing: return ChatterChannel.Wing;
                case ChatterNet.Allied: return ChatterChannel.Allied;
                case ChatterNet.Enemy: return ChatterChannel.Enemy;
                default:
                    if (character == "ground" || character == "paratrooper" ||
                        evt == "command.basetaken" || evt == "command.baselost" || evt == "command.basewithdraw" ||
                        evt == "command.insertion" || evt == "command.survivor.ground" || evt == "command.survivor.paratrooper" ||
                        evt == "command.sa74.ground" || evt == "command.sa74.last")
                        return ChatterChannel.Ground;
                    if (character == "captain" ||
                        evt == "command.carrierevac" || evt == "command.shiplost" || evt == "command.survivor.captain")
                        return ChatterChannel.Naval;
                    return ChatterChannel.Command;
            }
        }
    }

    internal enum ChatterPriority : byte { Ambient, Status, Tactical, Emergency }

    internal static class ChatterShed
    {
        public static int Rank(bool scripted, ChatterPriority priority) => scripted ? 100 : (int)priority;
    }

    internal enum ChatterLevel : byte { Off, Essential, Full }

    internal static class ChatterStations
    {
        public const string Awacs = "SKYWATCH";
    }

    internal sealed class ChatterSpeaker
    {
        public readonly string Id;
        public readonly ChatterNet Net;
        public string Callsign, Persona, Character;

        public System.Func<bool> CanTalk;

        public ChatterSpeaker(string id, ChatterNet net, string callsign, string persona = null, string character = null)
        {
            Id = id;
            Net = net;
            Callsign = callsign;
            Persona = persona;
            Character = character;
        }
    }

    internal struct ChatterAired
    {
        public float Time;
        public ChatterNet Net;
        public ChatterPriority Priority;
        public string Speaker, SpeakerId, Event, LineId, Text;

        public string Role;

        public string Persona, Character;

        public float Seconds;

        public bool Cut;

        public bool Scripted;
    }

    internal sealed class ChatterLog
    {
        public const int Capacity = 128;
        private readonly ChatterAired[] lines = new ChatterAired[Capacity];
        private int next;

        public int Count { get; private set; }

        public long Total { get; private set; }

        public ChatterAired this[int i] => lines[(next - Count + i + Capacity) % Capacity];

        public void Push(in ChatterAired line)
        {
            lines[next] = line;
            next = (next + 1) % Capacity;
            if (Count < Capacity) Count++;
            Total++;
        }

        public float TimeAt(int i) => this[i].Time;

        public string TextAt(int i)
        {
            ChatterAired line = this[i];
            return string.IsNullOrEmpty(line.Speaker) ? line.Text : line.Speaker + ": " + line.Text;
        }

        public void Clear()
        {
            Count = 0;
            next = 0;
            Total = 0;
        }
    }
}
