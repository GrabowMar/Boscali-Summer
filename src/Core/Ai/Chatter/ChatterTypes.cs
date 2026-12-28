using System;

namespace BoscaliSummer.Core.Ai.Chatter;

internal enum ChatterNet : byte { Wing, Awacs, Tower, Command, Enemy, Allied }

internal enum ChatterChannel : byte { Awacs, Ground, Naval, Command, Tower, Wing, Allied, Enemy }

internal enum ChatterDensity : byte { Minimal, Standard, Full }

internal enum ChatterPriority : byte { Ambient, Status, Tactical, Emergency }

internal enum ChatterLevel : byte { Off, Essential, Full }

internal interface IChatterSettings
{
    ChatterLevel Radio { get; }
    string VoicePacks { get; }
    string PackConditions { get; }
    float VoicePackVolume { get; }
    string DataRoot { get; }
    bool AnswerDown(bool yes);
    string AnswerKey(bool yes);
}

internal static class ChatterChannels
{
    public const int Count = 8;

    private static readonly string[] Tags = { "AWACS", "GND", "NAVY", "CMD", "TWR", "FLT", "ALLY", "SIGINT" };

    public static string Tag(ChatterChannel channel) => Tags[(int)channel];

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
                    evt == "command.basetaken" || evt == "command.baselost" ||
                    evt == "command.insertion")
                    return ChatterChannel.Ground;
                if (character == "captain" ||
                    evt == "command.carrierevac" || evt == "command.shiplost")
                    return ChatterChannel.Naval;
                return ChatterChannel.Command;
        }
    }
}

internal static class ChatterShed
{
    public static int Rank(bool scripted, ChatterPriority priority) => scripted ? 100 : (int)priority;
}

internal static class ChatterStations
{
    public const string Awacs = "SKYWATCH";
}

internal sealed class ChatterSpeaker
{
    public readonly string Id;
    public readonly ChatterNet Net;
    public string Callsign, Persona, Character;
    public Func<bool> CanTalk;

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
    public ChatterChannel Channel;
    public ChatterPriority Priority;
    public string Speaker, SpeakerId, Event, LineId, Text;

    // Recorded fragment keys and ChatterSpeech.WordPrefix + "<words>" for spoken tokens, played back to back; empty: subtitle only.
    public string[] Segments;

    public string Role;
    public string Persona, Character;
    public float Seconds;
    public bool Cut;
    public bool Scripted;
}

/// <summary>
/// Ring of the most recently aired radio lines with speaker, text and time, oldest first, read to see how long the radio
/// has been quiet; a full ring overwrites its oldest line.
/// </summary>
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
