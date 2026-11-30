using System;
using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Core.Chatter
{
    internal sealed class ChatterDirector
    {
        public const int Capacity = 24;
        public const float RepeatSeconds = 15f, GapSeconds = 0.35f, ExchangePauseSeconds = 0.9f;
        public const float MinAirSeconds = 1.3f, MaxAirSeconds = 9f;
        public const float ChannelGapSeconds = 2f, ImportantSeconds = 45f, SaySeconds = 30f, RepeatMemorySeconds = 120f;

        public readonly ChatterLibrary Library = new ChatterLibrary();
        public readonly ChatterLog Log = new ChatterLog();

        public readonly HashSet<string> Conditions = new HashSet<string>(StringComparer.Ordinal);

        public ChatterLevel Level = ChatterLevel.Full;

        public ChatterDensity Density = ChatterDensity.Standard;

        public string Lead = "Lead";
        public Action<ChatterAired> Aired;

        public Func<bool> Ready;

        public Func<ChatterChannel, bool> ChannelEnabled;

        private sealed class Entry
        {
            public ChatterSpeaker Speaker;
            public ChatterChannel Channel;
            public ChatterPriority Priority;
            public string Key, Event, LineId, Text, Role, Throttle;
            public string[] Segments;
            public bool Important;
            public float Born;
            public int Exchange;
        }

        private readonly List<Entry> pending = new List<Entry>(Capacity);
        private readonly HashSet<string> pendingKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly Stack<Entry> pool = new Stack<Entry>(Capacity);
        private readonly Dictionary<string, float> lastAired = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> lastThrottle = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> lastSay = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<(string Speaker, string Event), HashSet<string>> used = new Dictionary<(string, string), HashSet<string>>();
        private readonly HashSet<string> usedExchanges = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<ChatterLineDef> scratch = new List<ChatterLineDef>();
        private readonly List<ChatterExchangeDef> scratchExchanges = new List<ChatterExchangeDef>();
        private readonly List<string> scratchKeys = new List<string>();
        private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly float[] lastTactical = new float[ChatterChannels.Count];
        private readonly StringBuilder words = new StringBuilder(160);
        private Random rng = new Random(1);

        private float busyUntil = float.NegativeInfinity;
        private float scriptedUntil = float.NegativeInfinity;
        private float lastDiscretionary = float.NegativeInfinity;
        private float nextPrune = float.NegativeInfinity;
        private ChatterPriority onAir;
        private bool importantOnAir;
        private ChatterExchangeDef exchange;
        private ChatterSpeaker[] cast;
        private int exchangeSerial, exchangeStep;
        private bool stepWaiting;
        private float nextStepAt;

        public ChatterDirector() => Array.Fill(lastTactical, float.NegativeInfinity);

        public int Pending => pending.Count;
        public int AiredCount { get; private set; }
        public int DroppedCount { get; private set; }
        public bool ExchangeRunning => exchange != null;

        public float LastUrgent { get; private set; } = float.NegativeInfinity;

        public readonly HashSet<string> Unknown = new HashSet<string>(StringComparer.Ordinal);

        public bool Busy(float now) => now < System.Math.Max(busyUntil, scriptedUntil);

        // Silence a discretionary (Ambient/Status) line needs since the last one.
        public static float GapFor(ChatterDensity density) =>
            density == ChatterDensity.Minimal ? 25f : density == ChatterDensity.Full ? 3f : 10f;

        public void Reset(int seed)
        {
            ClearPending();
            lastAired.Clear();
            lastThrottle.Clear();
            lastSay.Clear();
            used.Clear();
            usedExchanges.Clear();
            Log.Clear();
            Conditions.Clear();
            rng = new Random(seed);
            busyUntil = float.NegativeInfinity;
            scriptedUntil = float.NegativeInfinity;
            lastDiscretionary = float.NegativeInfinity;
            nextPrune = float.NegativeInfinity;
            Array.Fill(lastTactical, float.NegativeInfinity);
            onAir = default;
            importantOnAir = false;
            LastUrgent = float.NegativeInfinity;
            exchange = null;
            cast = null;
            AiredCount = DroppedCount = 0;
        }

        private bool ChannelAllowed(ChatterChannel channel) => ChannelEnabled == null || ChannelEnabled(channel);

        private bool Shed(ChatterPriority priority) =>
            priority == ChatterPriority.Ambient && (Level == ChatterLevel.Essential || Density == ChatterDensity.Minimal);

        private bool Gapped(float now, ChatterPriority priority) => priority <= ChatterPriority.Status && now - lastDiscretionary < GapFor(Density);

        // Cheap gates first: a refused call builds no key, entry or text.
        public bool Raise(float now, string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts)
        {
            if (speaker == null || string.IsNullOrEmpty(evt) || Level == ChatterLevel.Off) return false;
            ChatterChannel channel = ChatterChannels.Of(speaker.Net, speaker.Character, evt);
            if (!ChannelAllowed(channel)) return false;
            if (!Library.Events.TryGetValue(evt, out ChatterEventDef def)) { Unknown.Add(evt); return false; }
            if (Shed(def.Priority)) return false;
            bool important = Important(evt);
            // The density gap is enforced at air time (Eligible): a gapped line waits instead of being lost.
            string throttle = !important && def.ThrottleSeconds > 0f ? def.Throttle : null;
            if (throttle != null && (lastThrottle.TryGetValue(throttle, out float at) && now - at < def.ThrottleSeconds || ThrottlePending(throttle))) return false;
            key = key ?? evt + ":" + speaker.Id;
            Entry same = important ? PendingImportant(evt) : null;
            if (same == null ? Repeat(now, key, important) : key != same.Key && pendingKeys.Contains(key)) return false;
            ChatterLineDef line = Pick(def, speaker, facts);
            if (line == null) return false;

            // At most one pending report per important event: the newest replaces it.
            Entry e = same ?? Rent();
            if (same != null) pendingKeys.Remove(same.Key);
            e.Speaker = speaker;
            e.Channel = channel;
            e.Priority = def.Priority;
            e.Key = key;
            e.Event = evt;
            e.LineId = line.Id;
            e.Text = Fill(line.Text, line.Tokens, line.Segments, speaker, facts, out e.Segments);
            e.Born = now;
            e.Important = important;
            e.Exchange = 0;
            e.Throttle = throttle;
            e.Role = Fact(facts, "base") ?? Fact(facts, "title") ?? Fact(facts, "runway") ?? Fact(facts, "bra") ??
                Fact(facts, "clock") ?? Fact(facts, "target") ?? Fact(facts, "type");
            if (same != null) { pendingKeys.Add(key); return true; }
            return Enqueue(now, e);
        }

        public bool Say(float now, ChatterSpeaker speaker, string key, string text, ChatterPriority priority)
        {
            if (speaker == null || string.IsNullOrWhiteSpace(text) || string.IsNullOrEmpty(key) || Level == ChatterLevel.Off) return false;
            ChatterChannel channel = ChatterChannels.Of(speaker.Net, speaker.Character, "say");
            if (!ChannelAllowed(channel) || Shed(priority) || Gapped(now, priority)) return false;
            if (lastSay.TryGetValue(speaker.Id, out float at) && now - at < SaySeconds) return false;
            if (Repeat(now, key)) return false;
            Entry e = Rent();
            e.Speaker = speaker;
            e.Channel = channel;
            e.Priority = priority;
            e.Key = key;
            e.Event = "say";
            e.LineId = e.Role = null;
            e.Text = ChatterLibrary.Clean(text);
            e.Segments = Array.Empty<string>();
            e.Born = now;
            e.Important = false;
            e.Exchange = 0;
            if (!Enqueue(now, e)) return false;
            lastSay[speaker.Id] = now;
            return true;
        }

        public bool Scripted(float now, in ChatterAired line, bool present = true)
        {
            if (string.IsNullOrWhiteSpace(line.Text) || !(line.Seconds > 0f) || float.IsInfinity(line.Seconds)) return false;
            ChatterAired aired = line;
            aired.Time = now;
            aired.Channel = ChatterChannels.Of(line.Net, line.Character, "scenario");
            aired.Priority = ChatterPriority.Tactical;
            aired.Event = "scenario";
            aired.Scripted = true;
            bool emergency = now < busyUntil && (onAir == ChatterPriority.Emergency || importantOnAir);
            aired.Cut = Busy(now) && !emergency;
            CancelExchange();
            scriptedUntil = now + aired.Seconds;
            if (!emergency)
            {
                busyUntil = scriptedUntil;
                onAir = aired.Priority;
            }
            LastUrgent = now;
            AiredCount++;
            Log.Push(aired);
            if (present) Aired?.Invoke(aired);
            return true;
        }

        public void EndScripted()
        {
            if (onAir == ChatterPriority.Tactical && busyUntil == scriptedUntil) busyUntil = float.NegativeInfinity;
            scriptedUntil = float.NegativeInfinity;
        }

        private bool Repeat(float now, string key, bool important = false) =>
            pendingKeys.Contains(key) || !important && lastAired.TryGetValue(key, out float at) && now - at < RepeatSeconds;

        private bool ThrottlePending(string throttle)
        {
            foreach (Entry e in pending) if (e.Throttle == throttle) return true;
            return false;
        }

        // True while the key waits in the queue or aired within the last seconds (remembered up to RepeatMemorySeconds).
        public bool Recent(string key, float now, float seconds) =>
            key != null && (pendingKeys.Contains(key) || AiredWithin(key, now, seconds));

        public bool AiredWithin(string key, float now, float seconds) =>
            key != null && lastAired.TryGetValue(key, out float at) && now - at < seconds;

        private Entry PendingImportant(string evt)
        {
            foreach (Entry e in pending) if (e.Important && e.Event == evt) return e;
            return null;
        }

        internal static bool Important(string evt) => evt == "command.basetaken" || evt == "command.baselost" ||
            evt == "command.enemybase" || evt == "command.superevent" || evt.StartsWith("command.superevent.", StringComparison.Ordinal);

        public void Silence()
        {
            ClearPending();
            CancelExchange();
            busyUntil = float.NegativeInfinity;
            importantOnAir = false;
        }

        private Entry Rent() => pool.Count > 0 ? pool.Pop() : new Entry();

        private void Return(Entry e)
        {
            e.Speaker = null;
            e.Segments = null;
            e.Key = e.Event = e.LineId = e.Text = e.Role = e.Throttle = null;
            pool.Push(e);
        }

        private Entry Take(int index)
        {
            Entry e = pending[index];
            pending.RemoveAt(index);
            pendingKeys.Remove(e.Key);
            return e;
        }

        private void ClearPending()
        {
            foreach (Entry e in pending) Return(e);
            pending.Clear();
            pendingKeys.Clear();
        }

        private bool Enqueue(float now, Entry entry)
        {
            if (entry.Priority >= ChatterPriority.Tactical)
            {
                LastUrgent = now;
                if (entry.Exchange == 0) CancelExchange();
            }
            int ordinary = 0;
            foreach (Entry item in pending) if (!item.Important) ordinary++;

            if (!entry.Important && ordinary >= Capacity)
            {
                int worst = -1;
                for (int i = 0; i < pending.Count; i++)
                    if (!pending[i].Important && (worst < 0 || pending[i].Priority < pending[worst].Priority || pending[i].Priority == pending[worst].Priority && pending[i].Born < pending[worst].Born)) worst = i;
                if (worst < 0 || pending[worst].Priority >= entry.Priority) { DroppedCount++; Return(entry); return false; }
                Drop(worst);
            }
            pending.Add(entry);
            pendingKeys.Add(entry.Key);
            return true;
        }

        private void Drop(int index)
        {
            Entry e = Take(index);
            DroppedCount++;
            if (e.Exchange != 0 && e.Exchange == exchangeSerial) CancelExchange();
            Return(e);
        }

        public static float Patience(ChatterPriority p)
        {
            switch (p)
            {
                case ChatterPriority.Emergency: return 4f;
                case ChatterPriority.Tactical: return 7f;
                case ChatterPriority.Status: return 12f;
                default: return 15f;
            }
        }

        public static float Airtime(string text) =>
            System.Math.Max(MinAirSeconds, System.Math.Min(MaxAirSeconds, 0.7f + 0.062f * (text?.Length ?? 0)));

        public void Hold(float now, float seconds)
        {
            if (!(seconds > 0f)) return;
            float until = now + System.Math.Min(seconds, 30f);
            if (until <= busyUntil) return;
            if (exchange != null && !stepWaiting) nextStepAt += until - busyUntil;
            busyUntil = until;
        }

        private static bool Discretionary(Entry e) => !e.Important && e.Exchange == 0 && e.Priority <= ChatterPriority.Status;

        // Density gap for discretionary lines, a per-channel gap between tactical calls; emergencies and important reports never wait.
        private bool Eligible(float now, Entry e)
        {
            if (Discretionary(e)) return now - lastDiscretionary >= GapFor(Density);
            return e.Important || e.Priority != ChatterPriority.Tactical || now - lastTactical[(int)e.Channel] >= ChannelGapSeconds;
        }

        public void Tick(float now, Func<ChatterSpeaker, bool> alive = null)
        {
            if (Ready != null && !Ready()) return;
            if (exchange != null && !stepWaiting && now >= nextStepAt && now >= busyUntil && pending.Count == 0) QueueStep(now);

            for (int i = pending.Count - 1; i >= 0; i--)
                if (now - pending[i].Born > (pending[i].Important ? ImportantSeconds : Patience(pending[i].Priority) + (Discretionary(pending[i]) ? GapFor(Density) : 0f))) Drop(i);

            while (pending.Count > 0)
            {
                int best = -1;
                for (int i = 0; i < pending.Count; i++)
                {
                    if (!Eligible(now, pending[i])) continue;
                    if (best < 0 || Rank(pending[i]) > Rank(pending[best]) || Rank(pending[i]) == Rank(pending[best]) && pending[i].Born < pending[best].Born) best = i;
                }
                if (best < 0) return;
                Entry e = pending[best];
                bool busy = Busy(now);
                ChatterPriority priority = now < busyUntil ? onAir : ChatterPriority.Tactical;
                // Emergencies cut anything but another emergency, important reports included.
                if (busy && (importantOnAir && e.Priority < ChatterPriority.Emergency || !(e.Priority >= ChatterPriority.Tactical && e.Priority > priority))) return;
                if (!busy && now < System.Math.Max(busyUntil, scriptedUntil) + GapSeconds && e.Priority < ChatterPriority.Emergency) return;
                if ((alive != null && !alive(e.Speaker)) || !ChannelAllowed(e.Channel)) { Drop(best); continue; }
                Take(best);
                Air(now, e, busy);
                Return(e);
                return;
            }
        }

        private void Air(float now, Entry e, bool cut)
        {
            float seconds = Airtime(e.Text);
            busyUntil = now + seconds;
            onAir = e.Priority;
            importantOnAir = e.Important;
            Prune(now);
            lastAired[e.Key] = now;
            if (e.Throttle != null) lastThrottle[e.Throttle] = now;
            if (Discretionary(e)) lastDiscretionary = now;
            if (e.Priority == ChatterPriority.Tactical) lastTactical[(int)e.Channel] = now;
            if (e.Priority >= ChatterPriority.Tactical) LastUrgent = now;
            if (e.Exchange != 0 && e.Exchange == exchangeSerial)
            {
                stepWaiting = false;
                if (exchangeStep >= exchange.Steps.Count) { exchange = null; cast = null; }
                else nextStepAt = busyUntil + ExchangePauseSeconds;
            }
            var aired = new ChatterAired
            {
                Time = now, Net = e.Speaker.Net, Channel = e.Channel, Priority = e.Priority, Speaker = e.Speaker.Callsign, SpeakerId = e.Speaker.Id,
                Event = e.Event, LineId = e.LineId, Text = e.Text, Segments = e.Segments, Seconds = seconds, Cut = cut,
                Persona = e.Speaker.Persona, Character = e.Speaker.Character, Role = e.Role,
            };
            AiredCount++;
            Log.Push(aired);
            Aired?.Invoke(aired);
        }

        // Forget repeat keys and say stamps nobody can hit any more, at most every 30 s.
        private void Prune(float now)
        {
            if (now < nextPrune) return;
            nextPrune = now + 30f;
            Prune(lastAired, now - RepeatMemorySeconds);
            Prune(lastSay, now - SaySeconds);
        }

        private void Prune(Dictionary<string, float> stamps, float before)
        {
            foreach (KeyValuePair<string, float> kv in stamps) if (kv.Value < before) scratchKeys.Add(kv.Key);
            foreach (string k in scratchKeys) stamps.Remove(k);
            scratchKeys.Clear();
        }

        // Emergencies outrank everything, important reports included ("Emergency: never delayed").
        private static int Rank(Entry entry) =>
            entry.Priority == ChatterPriority.Emergency ? 16 + (entry.Important ? 1 : 0) : (entry.Important ? 8 : 0) + (int)entry.Priority;

        private ChatterLineDef Pick(ChatterEventDef def, ChatterSpeaker speaker, (string Name, string Value)[] facts)
        {
            // Character lines beat persona lines beat anybody lines.
            for (int tier = 0; tier < 3 && scratch.Count == 0; tier++)
            {
                if (tier == 0 && string.IsNullOrEmpty(speaker.Character) || tier == 1 && string.IsNullOrEmpty(speaker.Persona)) continue;
                foreach (ChatterLineDef line in def.Lines)
                {
                    bool who = tier == 0 ? line.Who[0] == '@' && Fits(speaker, line.Who) : line.Who == (tier == 1 ? speaker.Persona : "*");
                    if (who && Holds(line.Need, line.Forbid) && Fillable(line.Tokens, facts)) scratch.Add(line);
                }
            }
            if (scratch.Count == 0) return null;
            if (used.Count > 512) used.Clear();
            if (!used.TryGetValue((speaker.Id, def.Id), out HashSet<string> seen)) used[(speaker.Id, def.Id)] = seen = new HashSet<string>(StringComparer.Ordinal);
            int fresh = 0;
            foreach (ChatterLineDef line in scratch) if (!seen.Contains(line.Id)) fresh++;
            if (fresh == 0) { seen.Clear(); fresh = scratch.Count; }
            int pick = rng.Next(fresh);
            ChatterLineDef chosen = null;
            foreach (ChatterLineDef line in scratch)
                if (!seen.Contains(line.Id) && pick-- == 0) { chosen = line; break; }
            scratch.Clear();
            seen.Add(chosen.Id);
            return chosen;
        }

        private bool Holds(string[] need, string[] forbid)
        {
            foreach (string c in need) if (!Conditions.Contains(c)) return false;
            foreach (string c in forbid) if (Conditions.Contains(c)) return false;
            return true;
        }

        private bool Fillable(string[] tokens, (string Name, string Value)[] facts)
        {
            foreach (string token in tokens)
            {
                if (token == "callsign" || token == "lead") continue;
                if (Fact(facts, token) != null) continue;
                if (Library.Lists.TryGetValue(token, out List<string> list) && list.Count > 0) continue;
                return false;
            }
            return true;
        }

        private static string Fact((string Name, string Value)[] facts, string name)
        {
            if (facts != null)
                foreach ((string Name, string Value) f in facts)
                    if (f.Name == name && !string.IsNullOrEmpty(f.Value)) return f.Value;
            return null;
        }

        // Fills the subtitle and the playback keys from one draw per token, so text and voice agree.
        private string Fill(string text, string[] tokens, ChatterSegment[] segments, ChatterSpeaker speaker, (string Name, string Value)[] facts, out string[] spoken)
        {
            values.Clear();
            foreach (string name in tokens)
            {
                if (values.ContainsKey(name)) continue;
                string value = Fact(facts, name);
                if (value == null)
                {
                    if (name == "callsign") value = speaker.Callsign;
                    else if (name == "lead") value = Lead;
                    else if (Library.Lists.TryGetValue(name, out List<string> list) && list.Count > 0) value = list[rng.Next(list.Count)];
                }
                values[name] = value;
            }

            spoken = Array.Empty<string>();
            if (segments != null && segments.Length > 0)
            {
                int n = 0;
                spoken = new string[segments.Length];
                foreach (ChatterSegment s in segments)
                {
                    if (s.Token == null) { spoken[n++] = s.Key; continue; }
                    values.TryGetValue(s.Token, out string value);
                    string said = ChatterSpeech.Words(s.Token, value);
                    if (said != null) spoken[n++] = ChatterSpeech.WordPrefix + said;
                }
                if (n < spoken.Length) Array.Resize(ref spoken, n);
            }

            if (tokens.Length == 0) return text;
            words.Clear();
            int from = 0;
            for (int at = text.IndexOf('<'); at >= 0; at = text.IndexOf('<', from))
            {
                int end = text.IndexOf('>', at);
                words.Append(text, from, at - from);
                values.TryGetValue(text.Substring(at + 1, end - at - 1).ToLowerInvariant(), out string value);
                words.Append(value);
                from = end + 1;
            }
            words.Append(text, from, text.Length - from);
            return ChatterLibrary.Clean(words.ToString());
        }

        public bool StartExchange(float now, IReadOnlyList<ChatterSpeaker> candidates)
        {
            if (Level != ChatterLevel.Full || Density == ChatterDensity.Minimal || exchange != null || candidates == null || candidates.Count < 2) return false;
            if (!ChannelAllowed(ChatterChannel.Wing)) return false;
            var roles = new ChatterSpeaker[ChatterExchangeDef.MaxRoles];
            for (int pass = 0; pass < 2; pass++)
            {
                scratchExchanges.Clear();
                bool scene = false;
                foreach (ChatterExchangeDef x in Library.Exchanges)
                {
                    if (usedExchanges.Contains(x.Id) || !Holds(x.When, Array.Empty<string>()) || !Cast(x, candidates, roles, 0)) continue;
                    if (x.When.Length > 0 && !scene) { scene = true; scratchExchanges.Clear(); }
                    if (scene == x.When.Length > 0) scratchExchanges.Add(x);
                }
                if (scratchExchanges.Count > 0) break;

                if (pass == 0) usedExchanges.Clear();
            }
            if (scratchExchanges.Count == 0) return false;
            ChatterExchangeDef chosen = scratchExchanges[rng.Next(scratchExchanges.Count)];
            scratchExchanges.Clear();
            Shuffle(candidates, out List<ChatterSpeaker> shuffled);
            Cast(chosen, shuffled, roles, 0);
            usedExchanges.Add(chosen.Id);
            exchange = chosen;
            cast = roles;
            exchangeSerial++;
            if (exchangeSerial == 0) exchangeSerial = 1;
            exchangeStep = 0;
            stepWaiting = false;
            QueueStep(now);
            return exchange != null;
        }

        public void CancelExchange()
        {
            if (exchange == null) return;
            int serial = exchangeSerial;
            exchange = null;
            cast = null;
            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].Exchange == serial) Return(Take(i));
        }

        private void QueueStep(float now)
        {
            ChatterStepDef step = exchange.Steps[exchangeStep];
            ChatterSpeaker speaker = cast[step.Role];
            Entry e = Rent();
            e.Speaker = speaker;
            e.Channel = ChatterChannels.Of(speaker.Net, speaker.Character, "exchange");
            e.Priority = ChatterPriority.Ambient;
            e.Key = "x:" + exchange.Id + ":" + exchangeStep;
            e.Event = "exchange." + exchange.Id;
            e.LineId = step.Id;
            e.Text = Fill(step.Text, step.Tokens ?? Array.Empty<string>(), step.Segments, speaker, null, out e.Segments);
            e.Role = null;
            e.Born = now;
            e.Important = false;
            e.Exchange = exchangeSerial;
            exchangeStep++;
            stepWaiting = true;
            if (!Enqueue(now, e)) CancelExchange();
        }

        private static bool Cast(ChatterExchangeDef x, IReadOnlyList<ChatterSpeaker> candidates, ChatterSpeaker[] roles, int role)
        {
            if (role >= x.RoleWho.Count) return true;
            string who = x.RoleWho[role];
            foreach (ChatterSpeaker c in candidates)
            {
                bool taken = false;
                for (int i = 0; i < role; i++) if (ReferenceEquals(roles[i], c)) taken = true;
                if (taken || !Fits(c, who)) continue;
                roles[role] = c;
                if (Cast(x, candidates, roles, role + 1)) return true;
            }
            roles[role] = null;
            return false;
        }

        private void Shuffle(IReadOnlyList<ChatterSpeaker> from, out List<ChatterSpeaker> into)
        {
            into = new List<ChatterSpeaker>(from);
            for (int i = into.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                ChatterSpeaker swap = into[i];
                into[i] = into[j];
                into[j] = swap;
            }
        }

        // "@character" without allocating "@" + Character.
        private static bool Fits(ChatterSpeaker speaker, string who) =>
            who == "*" || who == speaker.Persona ||
            who.Length > 1 && who[0] == '@' && speaker.Character != null && who.Length == speaker.Character.Length + 1 &&
            string.CompareOrdinal(who, 1, speaker.Character, 0, speaker.Character.Length) == 0;
    }
}
