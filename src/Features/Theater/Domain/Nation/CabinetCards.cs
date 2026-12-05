using System.Collections.Generic;

namespace BoscaliSummer.Features.Theater.Domain.Nation;

internal enum CardId : byte { WarCabinet, FallOf, VictoryAt, HeavyLosses, WarProfiteers, PeaceFeeler }

internal static class CabinetCards
{
    public const int Count = 6;
    public const float AnswerSeconds = 90f;
    public const float GapSeconds = 480f, RepeatSeconds = 900f;
    public const float WarCabinetAt = 300f;
    public const float AnsweredSeconds = 30f;

    private static readonly string[] Titles = { "WAR CABINET", "FALL OF {0}", "VICTORY AT {0}", "HEAVY LOSSES", "WAR PROFITEERS", "PEACE FEELER" };
    private static readonly string[] Kickers = { "THE CABINET MEETS", "BASE LOST", "BASE TAKEN", "THE SQUADRONS", "THE TREASURY", "THE ENEMY WRITES" };
    private static readonly string[] Art = { "cabinet_war_cabinet", "cabinet_fall_of", "cabinet_victory_at", "cabinet_heavy_losses", "cabinet_war_profiteers", "cabinet_peace_feeler" };

    private static readonly string[] Texts =
    {
        "The Premier calls the war cabinet. One doctrine, for the rest of the war; the other side will know by tonight.",
        "{0} has fallen. The papers want someone to blame; the Air Staff wants it back.",
        "The flag is up over {0}. The Premier wants a parade; the Air Staff wants to keep rolling.",
        "Four of our aircraft down in five minutes. The crews are tired and the papers count the empty bunks.",
        "The treasury is fat and the contractors fatter. The opposition asks who pays for this war.",
        "{0} sends word through a neutral embassy: talks, if we stop now.",
    };

    private static readonly string[][] Options =
    {
        new[]
        {
            "TOTAL WAR|=R1 GENERAL OFFENSIVE|=R2 AIR SURGE|=R3 STRATEGIC STRIKE",
            "FORTRESS|=R1 HOLD THE LINE|=R2 SHIELD|=R3 COUNTERATTACK",
            "SHADOW WAR|=R1 SABOTAGE|=R2 PROPAGANDA|=R3 DEFECTOR",
        },
        new[] { "VOW REVENGE|+WAR SUPPORT +5|=STAFF BOLD 5 MIN", "ORDERLY RETREAT|-WAR SUPPORT -5|=CAUTIOUS 5 MIN|+AI JETS +2" },
        new[] { "PARADE|+WAR SUPPORT +5|-FUNDS -1 000", "PRESS ON|+FREE WAVE|=NO COST" },
        new[] { "ROTATE CREWS|+WAR SUPPORT +5|-AI JETS -2 FOR 10 MIN", "FIGHT ON|-WAR SUPPORT -5|=JETS STAY UP" },
        new[] { "WINDFALL TAX|+FUNDS +3 000|-WAR SUPPORT -5", "LOOK AWAY|+PLANTS +25 % FOR 10 MIN|=NO COST" },
        new[] { "REFUSE|+WAR SUPPORT +10", "TALK|-WAR SUPPORT -10|+THEIRS -10 TOO" },
    };

    private static readonly int[] StaffChoices = { 0, 0, 1, 0, 1, 0 };

    public static bool Valid(int card) => card >= 0 && card < Count;
    public static int OptionCount(int card) => Valid(card) ? Options[card].Length : 0;
    public static int StaffChoice(int card) => Valid(card) ? StaffChoices[card] : 0;
    public static string Title(int card, string place) => Valid(card) ? Titles[card].Replace("{0}", place ?? "") : "";
    public static string ArtKey(int card) => Valid(card) ? Art[card] : "";

    public static string OptionLabel(int card, int option)
    {
        if (!Valid(card) || option < 0 || option >= Options[card].Length) return "";
        string s = Options[card][option];
        int bar = s.IndexOf('|');
        return bar < 0 ? s : s.Substring(0, bar);
    }

    public static bool Fill(NationView v, CabinetCard into)
    {
        int card = v.CabinetId;
        if (v.CabinetSerial <= 0 || !Valid(card)) return false;
        into.Serial = v.CabinetSerial;
        into.Card = card;
        into.ArtKey = Art[card];
        into.EmblemKey = card == (int)CardId.WarCabinet && v.CabinetChosen >= 0 ? Doctrines.ArtKey((Doctrine)(v.CabinetChosen + 1)) : "";
        into.Kicker = Kickers[card];
        into.Title = Title(card, v.CabinetPlace);
        into.Text = Texts[card].Replace("{0}", v.CabinetPlace ?? "");
        into.StaffChoice = v.CabinetStaff;
        into.Chosen = v.CabinetChosen;
        into.ChosenBy = v.CabinetChosenBy ?? "";
        into.SecondsLeft = v.CabinetLeft;
        into.SecondsTotal = AnswerSeconds;
        string[] options = Options[card];
        while (into.Options.Count < options.Length) into.Options.Add(new CabinetOption());
        while (into.Options.Count > options.Length) into.Options.RemoveAt(into.Options.Count - 1);
        for (int i = 0; i < options.Length; i++)
        {
            string[] parts = options[i].Split('|');
            CabinetOption o = into.Options[i];
            o.Label = parts[0];
            o.Chips.Clear();
            for (int c = 1; c < parts.Length; c++)
                o.Chips.Add(new CabinetChip { Text = parts[c].Substring(1), Tone = (sbyte)(parts[c][0] == '+' ? 1 : parts[c][0] == '-' ? -1 : 0) });
        }
        return true;
    }
}

internal struct CabinetChip
{
    public string Text;
    public sbyte Tone;
}

internal sealed class CabinetOption
{
    public string Label = "";
    public readonly List<CabinetChip> Chips = new List<CabinetChip>(4);
}

internal sealed class CabinetCard
{
    public int Serial, Card = -1;
    public string ArtKey = "", EmblemKey = "";
    public string Kicker = "", Title = "", Text = "";
    public readonly List<CabinetOption> Options = new List<CabinetOption>(3);
    public int StaffChoice, Chosen = -1;
    public string ChosenBy = "";
    public float SecondsLeft, SecondsTotal;
}
