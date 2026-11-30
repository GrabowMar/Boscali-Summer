using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Chatter;

namespace BoscaliSummer.Features.Chatter.Runtime
{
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
        public int Asked { get; private set; }
        public int Answered { get; private set; }

        public bool CanAsk(float now, string key) =>
            current == null && !string.IsNullOrEmpty(key) && !(cooldown.TryGetValue(key, out float until) && now < until);

        // The question with this key is waiting to air or open.
        public bool Holds(string key) => current != null && current.Key == key;

        public bool Ask(float now, string key, string evt, string speakerId, Action yes, Action no)
        {
            if (!CanAsk(now, key) || string.IsNullOrEmpty(evt)) return false;
            current = new Question { Key = key, Event = evt, SpeakerId = speakerId, Yes = yes, No = no, Born = now };
            Asked++;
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
            Answered++;
            (yes ? q.Yes : q.No)?.Invoke();
        }
    }
}
