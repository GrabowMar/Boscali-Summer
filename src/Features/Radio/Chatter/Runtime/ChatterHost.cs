using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Chatter;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Chatter.Presentation;

namespace BoscaliSummer.Features.Chatter.Runtime
{
    internal sealed class ChatterHost : MonoBehaviour, ISceneService, IChatter, IRadioChannels
    {
        private const string ResourcePrefix = "BoscaliSummer.Chatter.", PackExtension = ".chatter";
        private const long MaxPackBytes = 1024 * 1024;
        internal const float ClipWaitSeconds = 1.5f;
        private static readonly string[] Labels = { "AWACS", "GROUND", "NAVAL", "COMMAND", "TOWER", "WINGMEN", "ALLIED", "SIGINT" };

        private readonly ChatterDirector director = new ChatterDirector();
        private readonly ChatterQuestions questions = new ChatterQuestions();
        private readonly RadioAsks asks = new RadioAsks();
        private readonly Dictionary<string, ChatterSpeaker> stations = new Dictionary<string, ChatterSpeaker>(StringComparer.Ordinal);
        private readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);
        private readonly CommandNet command = new CommandNet();
        private FlightNets flight;
        private ChatterVoices voices;
        private readonly Func<ChatterSpeaker, bool> canTalk = s => s.CanTalk == null || s.CanTalk();
        private ChatterStrip strip;
        private IChatterSettings settings;
        private ManualLogSource log;
        private Func<ChatterChannel, bool> allows;
        private Func<ChatterChannel, float> volume;
        private Func<ChatterDensity> density;
        private Action<ChatterChannel, bool> setEnabled;
        private Action<ChatterChannel, float> setVolume;
        private Action<ChatterDensity> setDensity;
        private readonly float[] lastAired = new float[Labels.Length];
        private readonly List<AudioClip> clips = new List<AudioClip>();
        private readonly List<string> packWords = new List<string>();
        private string packConditions;
        private ChatterAired waiting;
        private bool hasWaiting, receiving = true;
        private float waitingSince, nextResolve, master;
        private float nextWorld;
        private bool receiverWasOn = true;
        private int aftermathRevision;
        private bool aftermathWasActive;
        private bool aftermathWasSilent;

        public static ChatterHost Instance { get; private set; }

        public ChatterDirector Director => director;

        public FlightNets Flight => flight;
        public float Now => Time.time;

        public void Configure(IChatterSettings chatterSettings, ManualLogSource logger, Func<ChatterChannel, bool> channelEnabled = null,
            Func<ChatterChannel, float> channelVolume = null, Func<ChatterDensity> trafficDensity = null, Func<bool> radioEffects = null,
            Action<ChatterChannel, bool> enable = null, Action<ChatterChannel, float> changeVolume = null, Action<ChatterDensity> changeDensity = null)
        {
            settings = chatterSettings;
            log = logger;
            allows = channelEnabled;
            volume = channelVolume;
            density = trafficDensity;
            setEnabled = enable;
            setVolume = changeVolume;
            setDensity = changeDensity;
            for (int i = 0; i < lastAired.Length; i++) lastAired[i] = float.NegativeInfinity;
            flight = new FlightNets(this, questions);
            voices = new ChatterVoices(logger, chatterSettings.DataRoot);
            ChatterAudio.Configure(channelVolume, radioEffects);
            director.Ready = () => voices.Warm;
            director.ChannelEnabled = channelEnabled;
            BoscaliSummer.Core.Fx.VisorSound.AddVoiceProbe(VoiceSounding);
            Instance = this;
            director.Aired += OnAired;
            LoadPacks();
        }

        internal static bool Receiving => !ModuleServices.TryGet<IRadioComms>(out var receiver) || receiver.ReceiveMilitary;
        private bool PrepareReceiver()
        {
            if (!Receiving || RadioAftermath.Blocking) return false;

            director.Level = settings?.Radio ?? ChatterLevel.Full;
            return true;
        }

        public bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts) =>
            PrepareReceiver() && Wanted(director.Raise(Time.time, evt, speaker, key, facts), speaker, evt);

        // An accepted line starts loading its clips now so they are usually in memory by air time.
        private bool Wanted(bool accepted, ChatterSpeaker speaker, string evt)
        {
            if (accepted) voices.Want(speaker, evt);
            return accepted;
        }

        public bool Say(ChatterSpeaker speaker, string key, string text, ChatterPriority priority = ChatterPriority.Status) =>
            PrepareReceiver() && director.Say(Time.time, speaker, key, text, priority);

        public bool Ask(ChatterSpeaker speaker, string evt, string key, Action yes, Action no = null, params (string Name, string Value)[] facts)
        {
            if (!PrepareReceiver() || speaker == null || Application.isBatchMode || !questions.Ask(Time.time, key, evt, speaker.Id, Guard(yes), Guard(no))) return false;
            if (Wanted(director.Raise(Time.time, evt, speaker, key, facts), speaker, evt)) return true;
            questions.Withdraw(key);
            return false;
        }

        public bool Answer(bool yes) => Acked(questions.Answer(Time.time, yes), yes);

        private static bool Acked(bool taken, bool yes)
        {
            if (taken) BoscaliSummer.Core.Fx.VisorSound.Play(yes ? BoscaliSummer.Core.Fx.VisorClip.Yes : BoscaliSummer.Core.Fx.VisorClip.No);
            return taken;
        }

        internal ChatterVoices Voices => voices;

        private Action Guard(Action action) => action == null ? null : () =>
        {
            try { action(); }
            catch (Exception e) { log?.LogWarning("[Chatter] a radio answer failed: " + e.Message); }
        };

        public bool Scripted(in ChatterAired line)
        {
            if (!isActiveAndEnabled || Application.isBatchMode || DynamicMap.mapMaximized || RadioAftermath.Blocking) return false;
            if (strip == null) strip = new ChatterStrip(transform);
            return director.Scripted(Time.time, line);
        }

        public void EndScripted()
        {
            director.EndScripted();
            strip?.ClearScripted();
        }

        public ChatterSpeaker Station(ChatterNet net, string callsign)
        {
            callsign = ChatterLibrary.Clean(callsign);
            if (callsign.Length > 32) callsign = callsign.Substring(0, 32);
            if (callsign.Length == 0) callsign = "CONTROL";
            string id = "station:" + (int)net + ":" + callsign;
            if (!stations.TryGetValue(id, out ChatterSpeaker speaker))
                stations[id] = speaker = new ChatterSpeaker(id, net, callsign, null, callsign.ToLowerInvariant().Replace(' ', '-'));
            return speaker;
        }

        public ChatterSpeaker NearTower(Vector3 at) => flight?.NearTower(at);

        public void Chime() => ChatterAudio.Chime();

        public int Count => Labels.Length;
        public string Label(int i) => i >= 0 && i < Labels.Length ? Labels[i] : "";
        public bool Enabled(int i) => allows == null || allows((ChatterChannel)i);
        public void SetEnabled(int i, bool on) { if (i >= 0 && i < Labels.Length) setEnabled?.Invoke((ChatterChannel)i, on); }
        public float Volume(int i) => volume == null ? 1f : volume((ChatterChannel)i);
        public void SetVolume(int i, float v) { if (i >= 0 && i < Labels.Length) setVolume?.Invoke((ChatterChannel)i, Mathf.Clamp01(v)); }
        public float SecondsSinceAired(int i) => i >= 0 && i < Labels.Length ? Time.time - lastAired[i] : float.PositiveInfinity;
        public ChatterDensity Density
        {
            get => density == null ? ChatterDensity.Standard : density();
            set => setDensity?.Invoke(value);
        }

        public void ResetForScene()
        {
            director.Reset(UnityEngine.Random.Range(1, int.MaxValue));
            questions.Reset();
            asks.Reset();
            stations.Clear();
            command.Reset();
            flight?.Reset();
            ChatterAudio.Reset();
            hasWaiting = false;
            for (int i = 0; i < lastAired.Length; i++) lastAired[i] = float.NegativeInfinity;
            if (voices != null && settings != null && !Application.isBatchMode) voices.Select(settings.VoicePacks, director.Library);
            strip?.Clear();
            nextWorld = 0f;
            receiverWasOn = Receiving;
            aftermathRevision = -1;
            aftermathWasActive = RadioAftermath.Blocking;
            aftermathWasSilent = false;
        }

        private void OnDisable()
        {
            strip?.Clear();
            hasWaiting = false;
            ChatterAudio.Reset();
        }

        private bool VoiceSounding() => voices != null && voices.Sounding;

        private void Hush()
        {
            director.Silence();
            hasWaiting = false;
            ChatterAudio.Reset();
            strip?.Clear();
        }

        private void OnDestroy()
        {
            BoscaliSummer.Core.Fx.VisorSound.RemoveVoiceProbe(VoiceSounding);
            director.Aired -= OnAired;
            command.Reset();
            flight?.Reset();
            voices?.Deactivate();
            ChatterAudio.Teardown();
            if (ReferenceEquals(Instance, this)) Instance = null;
            strip?.Destroy();
            strip = null;
        }

        private void Update()
        {
            if (settings == null) return;
            RadioAftermath.Advance(Time.time);
            voices.Tick();
            bool receive = true;
            master = settings.VoicePackVolume;
            if (ModuleServices.TryGet(out IRadioComms receiver)) { receive = receiver.ReceiveMilitary; master *= receiver.MilitaryVolume; }
            if (aftermathRevision != RadioAftermath.Revision)
            {
                aftermathRevision = RadioAftermath.Revision;
                bool stop = RadioAftermath.Blocking || aftermathWasActive;
                aftermathWasActive = RadioAftermath.Blocking;
                if (stop) { Hush(); questions.Reset(); }
            }
            if (!receive && receiverWasOn) { Hush(); questions.Reset(); }
            receiverWasOn = receiving = receive;
            ChatterAudio.Tick(master);

            director.Level = receive && !RadioAftermath.Blocking ? settings.Radio : ChatterLevel.Off;
            if (density != null) director.Density = density();
            bool silent = RadioAftermath.Silent(Time.time);
            if (silent && !aftermathWasSilent) Hush();
            aftermathWasSilent = silent;
            if (RadioAftermath.Blocking)
            {
                if (receive && settings.Radio != ChatterLevel.Off && master > 0f &&
                    RadioAftermath.TryEmergency(Time.time, voices.Warm, director.Busy(Time.time), out _))
                    Emergency();
                if (receive) director.Tick(Time.time, canTalk);
                Deliver(receive);
                strip?.Question(false, 0f, 0f, "", "", null);
                strip?.Tick(GameManager.GetLocalAircraft(out Aircraft survivor) && survivor != null);
                return;
            }
            bool flying = GameManager.GetLocalAircraft(out Aircraft me) && me != null;

            if (Time.time >= nextWorld)
            {
                nextWorld = Time.time + 2f;
                command.Tick(this, flying ? me : null);
                flight.Tick(flying ? me : null);
                if (flying)
                {
                    ReadWorld(me);
                    asks.Tick(this, me);
                    foreach (string evt in director.Unknown)
                        if (warned.Add(evt)) log?.LogWarning("[Chatter] no pack has the event '" + evt + "'; nothing is said for it.");
                }
            }
            if (receive) director.Tick(Time.time, canTalk);
            Deliver(receive);

            if (questions.Open && !BoscaliSummer.Core.Ui.MapTool.Typing())
            {
                if (settings.AnswerDown(true)) Acked(questions.Answer(Time.time, true), true);
                else if (settings.AnswerDown(false)) Acked(questions.Answer(Time.time, false), false);
            }
            questions.Tick(Time.time);
            bool open = questions.Open;
            strip?.Question(open, questions.Until - Time.time, questions.Window, open ? settings.AnswerKey(true) : null, open ? settings.AnswerKey(false) : null,
                Time.time - questions.AnsweredAt < ChatterQuestions.EchoSeconds ? questions.LastAnswer : null);
            strip?.Tick(flying);
        }

        private void ReadWorld(Aircraft me)
        {
            bool night = false, rain = false;
            if (ModuleServices.TryGet<IWeatherView>(out var weather))
            {
                var at = me.GlobalPosition();
                if (weather.TrySample(at.x, at.z, out var sample)) { night = sample.Night; rain = sample.Rain01 * (1f - Snow()) > 0.35f; }
            }
            Set("night", night);
            Set("rain", rain);

            string conditions = settings.PackConditions ?? "";
            if (conditions != packConditions)
            {
                foreach (string word in packWords) director.Conditions.Remove(word);
                packWords.Clear();
                foreach (string word in conditions.Split(','))
                    if (word.Trim().Length > 0) packWords.Add(word.Trim().ToLowerInvariant());
                packConditions = conditions;
            }
            foreach (string word in packWords) director.Conditions.Add(word);
        }

        // The "rain" lines talk about wet runways and rain; snowfall must not trigger them.
        private static float Snow() =>
            ModuleServices.TryGet(out IFlightEnvironmentView env) && env.TryGet(out FlightEnvironmentSnapshot snap) && snap.ValidWeather
                ? Mathf.Clamp01(snap.Snow01) : 0f;

        private void Emergency()
        {
            ChatterSpeaker speaker = Station(ChatterNet.Command, "THEATER COMMAND");
            speaker.Character = "sa74-emergency";
            director.Level = settings.Radio;
            try { director.Raise(Time.time, "command.sa74.release", speaker,
                "sa74-emergency:" + RadioAftermath.Revision + ":0"); }
            finally { director.Level = ChatterLevel.Off; }
        }

        public bool StripSuppressed { get; set; }

        private void Set(string condition, bool on)
        {
            if (on) director.Conditions.Add(condition); else director.Conditions.Remove(condition);
        }

        // A line whose clips are still loading waits up to ClipWaitSeconds (the director stays busy), then airs with what it has.
        private void OnAired(ChatterAired line)
        {
            // A line still waiting for clips was already counted as aired: present it without audio so its subtitle,
            // log entry and question are not lost.
            if (hasWaiting) { hasWaiting = false; Air(waiting, false, false); }
            if (line.Cut) ChatterAudio.Stop();
            if (!line.Scripted && master > 0f && receiving && !voices.Resolve(line, clips))
            {
                waiting = line;
                hasWaiting = true;
                waitingSince = Time.time;
                nextResolve = Time.time + 0.1f;
                director.Hold(Time.time, ClipWaitSeconds);
                return;
            }
            Air(line, false);
        }

        private void Deliver(bool receive)
        {
            if (!hasWaiting) return;
            if (!receive) { hasWaiting = false; return; }
            // Re-resolving allocates key strings: retry every 0.1 s, not every frame.
            if (Time.time < nextResolve && Time.time - waitingSince < ClipWaitSeconds) return;
            nextResolve = Time.time + 0.1f;
            bool ready = voices.Resolve(waiting, clips);
            if (!ready && Time.time - waitingSince < ClipWaitSeconds) return;
            hasWaiting = false;
            Air(waiting, true);
        }

        // clips holds what OnAired or Deliver resolved for this line.
        private void Air(ChatterAired line, bool late, bool sound = true)
        {
            ChatterChannel channel = ChatterChannels.Of(line.Net, line.Character, line.Event);
            if (sound && !line.Scripted && master > 0f && receiving)
            {
                float spoken = ChatterAudio.Transmit(channel, clips, ChatterVoices.Pan(line.SpeakerId), line.Cut, line.Seconds);
                if (spoken > 0f) line.Seconds = Mathf.Max(line.Seconds, spoken);
                if (spoken > 0f || late) director.Hold(Time.time, spoken > 0f ? spoken : line.Seconds);
            }
            clips.Clear();
            if ((int)channel < lastAired.Length) lastAired[(int)channel] = Time.time;

            if (questions.OnAired(line)) line.Seconds += ChatterQuestions.AnswerSeconds;
            if (strip == null && !Application.isBatchMode) strip = new ChatterStrip(transform);
            if (!StripSuppressed) strip?.Show(line);

            if (ModuleServices.TryGet<ITacticalLog>(out var tactical))
                tactical.Radio(ChatterStrip.Tag(channel) + " " + (line.Speaker ?? "").ToUpperInvariant() + ": " + line.Text);
        }

        private void LoadPacks()
        {
            director.Library.Clear();
            Assembly assembly = typeof(ChatterHost).Assembly;
            string[] names = assembly.GetManifestResourceNames();
            Array.Sort(names, StringComparer.Ordinal);
            int packs = 0;
            foreach (string name in names)
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(PackExtension, StringComparison.Ordinal)) continue;
                using (Stream stream = assembly.GetManifestResourceStream(name))
                using (var reader = new StreamReader(stream))
                    director.Library.Load(name.Substring(ResourcePrefix.Length), reader.ReadToEnd());
                packs++;
            }
            try
            {
                string dir = Path.Combine(Paths.ConfigPath, "BoscaliSummer", "chatter");
                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "*" + PackExtension);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    foreach (string file in files)
                    {
                        if (new FileInfo(file).Length > MaxPackBytes) { log?.LogWarning("[Chatter] " + Path.GetFileName(file) + " is over 1 MB and was skipped."); continue; }
                        director.Library.Load(Path.GetFileName(file), File.ReadAllText(file));
                        packs++;
                    }
                }
            }
            catch (Exception e)
            {
                log?.LogWarning("[Chatter] could not read the user packs: " + e.Message);
            }
            int shown = 0;
            foreach (string error in director.Library.Errors)
            {
                if (shown++ >= 20) { log?.LogWarning("[Chatter] ... and " + (director.Library.Errors.Count - 20) + " more pack errors."); break; }
                log?.LogWarning("[Chatter] " + error);
            }
            log?.LogInfo("[Chatter] " + packs + " packs: " + director.Library.Events.Count + " events, " + director.Library.Exchanges.Count + " exchanges.");
        }
    }
}
