using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    internal static class LogLine
    {
        public const string StampHex = "90A5AE", NeutralHex = "F3F0E8", ReadyHex = "8ED9BE", CautionHex = "F5BA56", DangerHex = "F39A96";

        private static readonly string[] DangerWords =
            { "destroyed", "demolished", "shot down", "downed", "sunk", "sank", "crashed", "killed", "levelled", "leveled", "wrecked", "nuclear", "mia" };
        private static readonly string[] ReadyWords =
            { "captured", "secured", "recaptured", "landed", "repaired", "resupplied", "defended", "escaped", "recovered", "rescued", "deployed", "complete" };
        private static readonly string[] CautionWords =
            { "intercepted", "engaged", "damaged", "launched", "fired", "jammed", "detected", "spotted", "incoming", "hit ", " hit", "strafed", "breach" };

        public static AvState Tone(string text)
        {
            if (string.IsNullOrEmpty(text)) return AvState.Inert;
            if (Has(text, DangerWords)) return AvState.Danger;
            if (Has(text, ReadyWords)) return AvState.Ready;
            return Has(text, CautionWords) ? AvState.Caution : AvState.Inert;
        }

        public static string Hex(AvState tone) =>
            tone == AvState.Danger ? DangerHex : tone == AvState.Ready ? ReadyHex : tone == AvState.Caution ? CautionHex : NeutralHex;

        public static string Rich(TacticalLogEntry entry) =>
            "<color=#" + StampHex + ">" + entry.Stamp + "</color>  <color=#" + Hex(Tone(entry.Text)) + ">" + entry.Category +
            " //</color>  <color=#" + NeutralHex + "><noparse>" + entry.Text + "</noparse></color>";

        private static bool Has(string line, string[] words)
        {
            foreach (string word in words)
            {
                int at = line.IndexOf(word, StringComparison.OrdinalIgnoreCase);

                if (at >= 0 && (word.Length > 3 || Edge(line, at - 1) && Edge(line, at + word.Length))) return true;
            }
            return false;
        }

        private static bool Edge(string line, int i) => i < 0 || i >= line.Length || !char.IsLetter(line[i]);
    }
}
