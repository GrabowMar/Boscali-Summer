using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Text filter of the hangar's aircraft list: each typed word must match the name or the designation, and kr37 also finds KR-37.</summary>
internal sealed class HangarSearch
{
    private string[] terms = Array.Empty<string>();

    public void Set(string text) =>
        terms = string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() :
            text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

    // Each word can match either column. Compare designations without separators
    // so "kr37" finds "KR-37" without allocating new strings on every refresh.
    public bool Matches(string code, string name)
    {
        foreach (string term in terms)
        {
            if (!string.IsNullOrEmpty(name) && name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (string.IsNullOrEmpty(code) || !CodeMatches(code, term)) return false;
        }
        return true;
    }

    private static bool Separator(char c) => c == '-' || c == '_' || c == '/' || c == ' ' || c == '‑' || c == '–';

    private static bool CodeMatches(string code, string term)
    {
        if (code.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        for (int start = 0; start < code.Length; start++)
        {
            int i = start, j = 0;
            bool matched = false;
            while (j < term.Length)
            {
                if (Separator(term[j])) { j++; continue; }
                while (i < code.Length && Separator(code[i])) i++;
                if (i == code.Length || char.ToUpperInvariant(code[i]) != char.ToUpperInvariant(term[j])) break;
                matched = true;
                i++;
                j++;
            }
            if (matched && j == term.Length) return true;
        }
        return false;
    }
}
