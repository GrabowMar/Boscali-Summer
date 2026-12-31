using System;
using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Wording that is no field of this class (domain code, the base game, lines from the host) is translated where it is shown, by
/// its English text. A key such as "Attack {0} with {1}" also finds its values. Game logic therefore only ever sees English.
/// </summary>
internal static partial class MfdStrings
{
    private sealed class Pattern
    {
        public string[] Literals;
        public int[] Holes;
        public int Weight;
        public string Translation;
    }

    private const int SeenLimit = 4096;
    private const char OpensWithValue = '\0';
    private static readonly char[] Breaks = { '·', '\n' };
    private static readonly char[] PartEdge = { ' ', '·' };
    private static readonly Dictionary<string, string> byEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<char, List<Pattern>> patterns = new Dictionary<char, List<Pattern>>();
    private static readonly Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly string[] caught = new string[8];

    /// <summary>The text as the player's language has it, or the text itself.</summary>
    internal static string Show(string text)
    {
        if (string.IsNullOrEmpty(text) || Language == English) return text;
        if (seen.TryGetValue(text, out string known)) return known;
        string found = Find(text) ?? text;
        if (seen.Count >= SeenLimit) seen.Clear();
        seen[text] = found;
        return found;
    }

    private static void ClearTexts()
    {
        byEnglish.Clear();
        patterns.Clear();
        seen.Clear();
    }

    private static void AddText(string english, string translation)
    {
        if (WithForm(english, 0) is string one && one != english)
        {
            // "{0} {0:track|tracks}" is shown as "1 track" or "5 tracks".
            AddText(one, translation);
            AddText(WithForm(english, 1), translation);
            return;
        }
        // Lines are looked up part by part, without the dots between the parts.
        english = english.Trim(PartEdge);
        translation = translation.Trim(PartEdge);
        if (Holes(english) == 0) { byEnglish.TryAdd(english, translation); return; }
        Pattern pattern = Compile(english);
        // Without real wording around the values it would match everything.
        if (pattern == null || pattern.Weight < 3) return;
        pattern.Translation = translation;
        char start = pattern.Literals[0].Length > 0 ? char.ToUpperInvariant(pattern.Literals[0][0]) : OpensWithValue;
        if (!patterns.TryGetValue(start, out List<Pattern> list)) patterns[start] = list = new List<Pattern>();
        int at = 0;
        while (at < list.Count && list[at].Weight >= pattern.Weight) at++;
        list.Insert(at, pattern);
    }

    private static Pattern Compile(string english)
    {
        var literals = new List<string>();
        var holes = new List<int>();
        int from = 0, weight = 0;
        for (int i = 0; i < english.Length; i++)
        {
            if (!Hole(english, i, out int index, out int end)) { if (char.IsLetter(english[i])) weight++; continue; }
            literals.Add(english.Substring(from, i - from));
            holes.Add(index);
            from = end + 1;
            i = end;
        }
        literals.Add(english.Substring(from));
        for (int i = 1; i < literals.Count - 1; i++) if (literals[i].Length == 0) return null;
        return new Pattern { Literals = literals.ToArray(), Holes = holes.ToArray(), Weight = weight };
    }

    private static string WithForm(string template, int form)
    {
        var sb = new StringBuilder(template.Length);
        for (int i = 0; i < template.Length; i++)
        {
            if (!Hole(template, i, out _, out int end) || template[i + 2] != ':') { sb.Append(template[i]); continue; }
            AppendPlural(sb, template, i + 3, end, form);
            i = end;
        }
        return sb.ToString();
    }

    private static string Find(string text)
    {
        bool letters = false, lower = false;
        foreach (char c in text) { letters |= char.IsLetter(c); lower |= char.IsLower(c); }
        if (!letters) return null;
        string found = byEnglish.TryGetValue(text, out string exact) ? exact
            : Match(char.ToUpperInvariant(text[0]), text) ?? Match(OpensWithValue, text) ?? Parts(text) ?? Counted(text);
        return found == null || lower ? found : found.ToUpperInvariant();
    }

    private static string Match(char start, string text)
    {
        if (!patterns.TryGetValue(start, out List<Pattern> list)) return null;
        foreach (Pattern p in list)
        {
            if (!Fits(p, text)) continue;
            for (int i = 0; i < caught.Length; i++)
                if (caught[i] != null && byEnglish.TryGetValue(caught[i], out string value)) caught[i] = value;
            return F(p.Translation, caught[0], caught[1], caught[2], caught[3], caught[4], caught[5], caught[6], caught[7]);
        }
        return null;
    }

    private static bool Fits(Pattern p, string text)
    {
        string[] literals = p.Literals;
        string first = literals[0], last = literals[literals.Length - 1];
        int at = first.Length, stop = text.Length - last.Length;
        if (stop <= at || !text.StartsWith(first, StringComparison.OrdinalIgnoreCase) || !text.EndsWith(last, StringComparison.OrdinalIgnoreCase)) return false;
        Array.Clear(caught, 0, caught.Length);
        for (int i = 1; i < literals.Length; i++)
        {
            int next = i == literals.Length - 1 ? stop : at + 1 < stop ? text.IndexOf(literals[i], at + 1, stop - at - 1, StringComparison.OrdinalIgnoreCase) : -1;
            if (next <= at) return false;
            caught[p.Holes[i - 1]] = text.Substring(at, next - at);
            at = next + literals[i].Length;
        }
        return true;
    }

    // "5 Tanks", "+12% income": the number stays, the word is looked up.
    private static string Counted(string text)
    {
        int n = 0;
        while (n < text.Length && (char.IsDigit(text[n]) || "+-.%".IndexOf(text[n]) >= 0)) n++;
        return n > 0 && n < text.Length && text[n] == ' ' && byEnglish.TryGetValue(text.Substring(n + 1), out string word)
            ? text.Substring(0, n + 1) + word : null;
    }

    // "DUG IN 13% · NO GROUPS": each part on its own.
    private static string Parts(string text)
    {
        if (text.IndexOfAny(Breaks) < 0) return null;
        var sb = new StringBuilder(text.Length + 16);
        bool any = false;
        int from = 0;
        while (from <= text.Length)
        {
            int end = text.IndexOfAny(Breaks, from);
            if (end < 0) end = text.Length;
            string part = text.Substring(from, end - from), core = part.Trim();
            string found = core.Length > 0 ? Find(core) : null;
            sb.Append(found == null ? part : part.Replace(core, found));
            if (end < text.Length) sb.Append(text[end]);
            any |= found != null;
            from = end + 1;
        }
        return any ? sb.ToString() : null;
    }
}
