using System;
using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>
/// The player's saved story progress: finished scenarios and remembered choices as plain text lines, and whether an earlier
/// campaign chapter still locks a later one.
/// </summary>
internal sealed class ScenarioProgress
{
    private readonly HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> flags = new HashSet<string>(StringComparer.Ordinal);

    public static ScenarioProgress Parse(string text)
    {
        var progress = new ScenarioProgress();
        foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            string[] parts = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0] == "done" && ScenarioDef.IsId(parts[1])) progress.done.Add(parts[1]);
            else if (parts.Length == 3 && parts[0] == "flag" && ScenarioDef.IsId(parts[1]) && ScenarioDef.IsId(parts[2]))
                progress.flags.Add(parts[1] + " " + parts[2]);
        }
        return progress;
    }

    public string Format()
    {
        var lines = new List<string>(done.Count + flags.Count);
        foreach (string id in done) lines.Add("done " + id);
        foreach (string flag in flags) lines.Add("flag " + flag);
        lines.Sort(StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (string line in lines) text.Append(line).Append('\n');
        return text.ToString();
    }

    public bool IsDone(string scenario) => scenario != null && done.Contains(scenario);

    public bool MarkDone(string scenario) => ScenarioDef.IsId(scenario) && done.Add(scenario);

    public bool Has(string saga, string flag) => saga != null && flag != null && flags.Contains(saga + " " + flag);

    public bool Set(string saga, string flag) => ScenarioDef.IsId(saga) && ScenarioDef.IsId(flag) && flags.Add(saga + " " + flag);

    public bool Unlocked(ScenarioDef script, IEnumerable<ScenarioDef> all)
    {
        if (script == null) return false;
        if (string.IsNullOrEmpty(script.Campaign) || script.Chapter <= 1) return true;
        foreach (ScenarioDef other in all)
            if (other.Campaign == script.Campaign && other.Chapter < script.Chapter && !IsDone(other.Id)) return false;
        return true;
    }
}
