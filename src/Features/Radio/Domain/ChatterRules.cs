using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Features.Radio.Domain;

/// <summary>
/// Maps the file name of a recorded voice clip to the radio events, lines or single words it can speak, WSO Yappinator
/// names such as firefox2 included.
/// </summary>
internal static class ChatterVoiceKeys
{
    private static readonly Dictionary<string, string[]> Exact = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        { "firefox2", new[] { "wing.fox2" } }, { "firefox3", new[] { "wing.fox3" } },
        { "firearm", new[] { "wing.magnum" } }, { "fireagm", new[] { "wing.rifle" } },
        { "killgeneric", new[] { "wing.splash" } }, { "killaircraft", new[] { "wing.splash" } },
        { "rwron", new[] { "wing.panic" } }, { "rwroff", new[] { "wing.defensiveclear" } },
        { "fuellow", new[] { "wing.joker", "wing.bingo" } }, { "touchdown", new[] { "wing.down" } },
        { "spawn", new[] { "wing.airborne" } }, { "takedamage", new[] { "wing.damaged" } }, { "eject", new[] { "wing.ejected" } },
        { "airbornerejoining", new[] { "wing.airborne" } }, { "unableorder", new[] { "wing.unable" } },
    };

    private static readonly Dictionary<string, string[]> Fallback = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        { "firemissile", new[] { "wing.fox2", "wing.fox3", "wing.magnum", "wing.rifle" } },
    };

    public static string Line(string lineId) => "id:" + lineId;

    public static string Word(string word) => "word:" + word;

    public static void Of(string fileName, string net, Func<string, bool> known, List<string> exact, List<string> fallback)
    {
        if (string.IsNullOrEmpty(fileName)) return;
        // Word bank: word-<word>[-take-<n>] speaks one spoken token word ("word-o'clock", "word-four").
        if (fileName.StartsWith("word-", StringComparison.OrdinalIgnoreCase) && fileName.Length > 5)
        {
            int take = fileName.IndexOf("-take-", StringComparison.OrdinalIgnoreCase);
            string word = fileName.Substring(5, (take > 5 ? take : fileName.Length) - 5).ToLowerInvariant();
            if (word.Length > 0) Add(exact, Word(word));
            return;
        }
        int start = -1;
        for (int i = 0; i <= fileName.Length; i++)
        {
            bool word = i < fileName.Length && char.IsLetterOrDigit(fileName[i]);
            if (word && start < 0) start = i;
            if (word || start < 0) continue;
            Token(fileName.Substring(start, i - start).ToLowerInvariant(), net, known, exact, fallback);
            start = -1;
        }
    }

    private static void Token(string token, string net, Func<string, bool> known, List<string> exact, List<string> fallback)
    {
        bool digits = true, hex = token.Length == 8;
        foreach (char c in token)
        {
            if (c < '0' || c > '9') digits = false;
            if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) hex = false;
        }
        if (hex) { Add(exact, Line(token)); return; }
        if (digits) return;
        if (Exact.TryGetValue(token, out string[] events)) { foreach (string e in events) Add(exact, e); return; }
        if (Fallback.TryGetValue(token, out events)) { foreach (string e in events) Add(fallback, e); return; }
        string evt = net + "." + token;
        if (known == null || known(evt)) Add(exact, evt);
    }

    private static void Add(List<string> list, string key)
    {
        if (!list.Contains(key)) list.Add(key);
    }
}

/// <summary>
/// Rules for one radio question at a time (YES / NO): the answer window opens when the line airs, silence counts as NO, and
/// the same question then rests on a cooldown.
/// </summary>
internal sealed class ChatterQuestions
{
    public const float AnswerSeconds = 8f, CooldownSeconds = 90f, PendingSeconds = 20f, EchoSeconds = 1.5f;

    private sealed class Question
    {
        public string Key, Event, SpeakerId;
        public Action Yes, No;
        public float Born, Until;
        public bool Open;
    }

    private readonly Dictionary<string, float> cooldown = new Dictionary<string, float>(StringComparer.Ordinal);
    private Question current;

    public bool Open => current != null && current.Open;
    public float Until => current != null && current.Open ? current.Until : 0f;
    public float Window { get; private set; }
    public string LastAnswer { get; private set; } = "";
    public float AnsweredAt { get; private set; } = float.NegativeInfinity;

    public bool CanAsk(float now, string key) =>
        current == null && !string.IsNullOrEmpty(key) && !(cooldown.TryGetValue(key, out float until) && now < until);

    // The question with this key is waiting to air or open.
    public bool Holds(string key) => current != null && current.Key == key;

    public bool Ask(float now, string key, string evt, string speakerId, Action yes, Action no)
    {
        if (!CanAsk(now, key) || string.IsNullOrEmpty(evt)) return false;
        current = new Question { Key = key, Event = evt, SpeakerId = speakerId, Yes = yes, No = no, Born = now };
        return true;
    }

    public void Withdraw(string key)
    {
        if (current != null && current.Key == key && !current.Open) current = null;
    }

    public bool OnAired(in ChatterAired line)
    {
        if (current == null || current.Open || line.Event != current.Event || line.SpeakerId != current.SpeakerId) return false;
        current.Open = true;
        Window = System.Math.Max(0f, line.Seconds) + AnswerSeconds;
        current.Until = line.Time + Window;
        return true;
    }

    public void Tick(float now)
    {
        if (current == null) return;
        if (!current.Open) { if (now - current.Born > PendingSeconds) current = null; return; }
        if (now >= current.Until) Close(now, false, "NO ANSWER");
    }

    public bool Answer(float now, bool yes)
    {
        if (!Open) return false;
        Close(now, yes, yes ? "YES" : "NO");
        return true;
    }

    public void Reset()
    {
        current = null;
        cooldown.Clear();
        LastAnswer = "";
        AnsweredAt = float.NegativeInfinity;
        Window = 0f;
    }

    private void Close(float now, bool yes, string echo)
    {
        Question q = current;
        current = null;
        cooldown[q.Key] = now + CooldownSeconds;
        LastAnswer = echo;
        AnsweredAt = now;
        (yes ? q.Yes : q.No)?.Invoke();
    }
}
