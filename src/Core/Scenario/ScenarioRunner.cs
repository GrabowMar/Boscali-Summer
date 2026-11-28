using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Scenario
{
    internal interface IScenarioStage
    {
        float Say(ScenarioCast cast, string text, float seconds, string voice);
        void Card(string title, string text, float seconds);
        void Hint(string text, float seconds);

        bool Waiting { get; }

        void Dip();

        void Video(string file);

        void Sky(string name);

        void Clock(float hour);

        void Enlist(ScenarioSide side);

        void Choose();

        void Seat(string aircraft, float x, float y, float z, float heading, float speed);

        void Leave();

        void Orders(string unit, string order, string target, float x, float z, float radius);

        void Reply(string prompt, string paragon, string renegade, float timeout);

        void Music(string file, float volume, bool loop);

        void Remember(string flag);

        void Finish();

        void Objectives(ActionKind verb, string[] names);

        void Countdown(string label, float seconds);

        void Ace(string unit, string callsign, string line);
    }

    internal interface IScenarioWorld
    {
        bool Destroyed(string unit);

        float Health(string unit);

        float Height { get; }

        bool Near(float x, float z, float range);
    }

    internal sealed class ScenarioRunner
    {
        public const int MaxQueued = 16;
        public const float LineGapSeconds = 0.4f, WatchSeconds = 0.5f;

        private readonly ScenarioDef def;
        private readonly IScenarioStage stage;
        private readonly Func<string, bool> remembered;
        private readonly HashSet<string> fired = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<ScenarioBeat> queue = new List<ScenarioBeat>();
        private readonly List<KeyValuePair<TriggerKind, string>> raised = new List<KeyValuePair<TriggerKind, string>>();
        private ScenarioBeat current;
        private int step;
        private float now, busyUntil, nextWatch, countdownEnds = -1f;
        private string countdownFlag;

        private readonly HashSet<ScenarioBeat> holding = new HashSet<ScenarioBeat>();

        public IScenarioWorld World;

        public Random Dice = new Random();

        public readonly HashSet<string> Flags = new HashSet<string>(StringComparer.Ordinal);

        public ScenarioSide Side;

        public float TextSpeed = 1f;

        public bool Finished { get; private set; }

        private ScenarioAction? replying;

        public bool Idle => current == null && queue.Count == 0 && raised.Count == 0 && now >= busyUntil && !stage.Waiting;

        public ScenarioRunner(ScenarioDef def, IScenarioStage stage, Func<string, bool> remembered = null)
        {
            this.def = def ?? throw new ArgumentNullException(nameof(def));
            this.stage = stage ?? throw new ArgumentNullException(nameof(stage));
            this.remembered = remembered;
        }

        public void Raise(TriggerKind kind, string name = null) => raised.Add(new KeyValuePair<TriggerKind, string>(kind, name));

        public static float ReadSeconds(string text, float speed = 1f)
        {
            float seconds = 1.2f + (text?.Length ?? 0) * 0.06f;
            return System.Math.Min(11f, System.Math.Max(2.5f, seconds)) / System.Math.Max(0.25f, speed);
        }

        public void Tick(float seconds)
        {
            now = seconds;
            foreach (ScenarioBeat beat in def.Beats)
                if (beat.Trigger == TriggerKind.Time && now >= beat.Seconds) Fire(beat);
            if (World != null && now >= nextWatch)
            {
                nextWatch = now + WatchSeconds;
                foreach (ScenarioBeat beat in def.Beats)
                {
                    if (beat.Trigger < TriggerKind.Destroyed || beat.Trigger > TriggerKind.Above) continue;
                    if (!Holds(beat)) holding.Remove(beat);
                    else if (holding.Add(beat)) Fire(beat);
                }
            }
            if (countdownEnds >= 0f && now >= countdownEnds)
            {
                countdownEnds = -1f;
                stage.Countdown(null, 0f);
                if (countdownFlag != null && Flags.Add(countdownFlag)) Raise(TriggerKind.Flag, countdownFlag);
            }

            for (int i = 0; i < raised.Count; i++)
            {
                foreach (ScenarioBeat beat in def.Beats)
                    if (beat.Trigger == raised[i].Key && beat.Trigger != TriggerKind.Time &&
                        (beat.Arg == null || string.Equals(beat.Arg, raised[i].Value, StringComparison.Ordinal))) Fire(beat);
            }
            raised.Clear();

            while (!stage.Waiting && now >= busyUntil)
            {
                if (current == null)
                {
                    if (queue.Count == 0) return;
                    current = queue[0];
                    queue.RemoveAt(0);
                    step = 0;
                }
                if (step >= current.Actions.Count) { current = null; continue; }
                Run(current.Actions[step++]);
            }
        }

        public void Answer(bool paragon)
        {
            if (replying == null) return;
            ScenarioAction offer = replying.Value;
            replying = null;
            string kind = paragon ? "paragon" : "renegade";
            string flag = offer.Name + "-" + kind;
            if (Flags.Add(flag)) Raise(TriggerKind.Flag, flag);
            int count = 1;
            while (Has(kind + "-" + count)) count++;
            Flags.Add(kind + "-" + count);
            stage.Remember(kind + "-" + count);
            Run(new ScenarioAction
            {
                Kind = ActionKind.Say, Name = offer.Title, Text = paragon ? offer.Paragon : offer.Renegade, Voice = paragon ? offer.ParagonVoice : offer.RenegadeVoice
            });
        }

        private void Fire(ScenarioBeat beat)
        {
            if ((!beat.Repeat || beat.Trigger == TriggerKind.Time) && fired.Contains(beat.Id)) return;
            if (beat.Side != ScenarioSide.Any && beat.Side != Side) return;
            if (beat.If != null && !Has(beat.If)) return;
            if (beat.Unless != null && Has(beat.Unless)) return;
            if (ReferenceEquals(current, beat) || queue.Contains(beat) || queue.Count >= MaxQueued) return;
            fired.Add(beat.Id);
            queue.Add(beat);
        }

        private bool Holds(ScenarioBeat beat)
        {
            switch (beat.Trigger)
            {
                case TriggerKind.Destroyed: return World.Destroyed(beat.Arg);
                case TriggerKind.Damaged:
                    float health = World.Health(beat.Arg);
                    return health >= 0f && health <= beat.Seconds;
                case TriggerKind.Near: return World.Near(beat.X, beat.Z, beat.Range);

                case TriggerKind.Below: return World.Height < beat.Seconds;
                default: return World.Height > beat.Seconds;
            }
        }

        private bool Has(string flag) => Flags.Contains(flag) || remembered != null && remembered(flag);

        private void Hold(float seconds) => busyUntil = now + System.Math.Max(0f, seconds);

        private void Run(ScenarioAction action)
        {
            switch (action.Kind)
            {
                case ActionKind.Say:
                    if (!def.Cast.TryGetValue(action.Name, out ScenarioCast cast)) return;
                    float seconds = ReadSeconds(action.Text, TextSpeed);
                    Hold(System.Math.Max(seconds, stage.Say(cast, action.Text, seconds, action.Voice)) + LineGapSeconds);
                    break;
                case ActionKind.Card:
                    stage.Card(action.Name, action.Text, action.Seconds);
                    Hold(action.Seconds);
                    break;
                case ActionKind.Hint:
                    stage.Hint(action.Text, action.Seconds);
                    break;
                case ActionKind.Wait:
                    Hold(action.Seconds);
                    break;
                case ActionKind.Dip:
                    stage.Dip();
                    break;
                case ActionKind.Video:
                    stage.Video(action.Name);
                    break;
                case ActionKind.Sky:
                    stage.Sky(action.Name);
                    break;
                case ActionKind.Clock:
                    stage.Clock(action.Seconds);
                    break;
                case ActionKind.Music:
                    stage.Music(action.Name, action.Seconds, action.Text == "loop");
                    break;
                case ActionKind.Enlist:
                    ScenarioParser.Side(action.Name, out ScenarioSide side);
                    stage.Enlist(side);
                    break;
                case ActionKind.Choose:
                    stage.Choose();
                    break;
                case ActionKind.Leave:
                    stage.Leave();
                    break;
                case ActionKind.Orders:
                    stage.Orders(action.Name, action.Title, action.Text, action.X, action.Z, action.Speed);
                    break;
                case ActionKind.Reply:
                    replying = action;
                    stage.Reply(action.Text, action.Paragon, action.Renegade, action.Seconds);
                    break;
                case ActionKind.Seat:
                    stage.Seat(action.Name, action.X, action.Y, action.Z, action.Heading, action.Speed);
                    break;
                case ActionKind.Flag:
                    if (Flags.Add(action.Name)) Raise(TriggerKind.Flag, action.Name);
                    break;
                case ActionKind.Unflag:
                    Flags.Remove(action.Name);
                    break;
                case ActionKind.Remember:
                    Flags.Add(action.Name);
                    stage.Remember(action.Name);
                    break;
                case ActionKind.Start:
                case ActionKind.Complete:
                case ActionKind.Cancel:
                    stage.Objectives(action.Kind, action.Names);
                    break;
                case ActionKind.Countdown:

                    countdownEnds = action.Text == null ? -1f : now + action.Seconds;
                    countdownFlag = action.Name;
                    stage.Countdown(action.Text, action.Seconds);
                    break;
                case ActionKind.Ace:
                    stage.Ace(action.Name, action.Title, action.Text);
                    break;
                case ActionKind.Random:
                    string picked = action.Names[Dice.Next(action.Names.Length)];
                    if (Flags.Add(picked)) Raise(TriggerKind.Flag, picked);
                    break;
                case ActionKind.Finish:
                    if (Finished) break;
                    Finished = true;
                    stage.Finish();
                    break;
            }
        }
    }
}
