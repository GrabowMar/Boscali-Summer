using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Presentation;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Runs the military radio for the local player: takes lines and questions from all features, waits for voice clips, plays
/// them, shows subtitles and reads the answer keys.
/// </summary>
internal sealed class ChatterService : MonoBehaviour, ISceneService, ChatterBus.IHost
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
    private RadioSettings settings;
    private ManualLogSource log;
    private PortLease<ChatterBus.IHost> chatterLease;
    private readonly float[] lastAired = new float[Labels.Length];
    private AudioClip clip;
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

    public static ChatterService Instance { get; private set; }

    public bool Active { get; private set; }
    public ChatterDirector Director => director;
    public FlightNets Flight => flight;
    public float Now => Time.time;

    public void Configure(RadioSettings radioSettings, ManualLogSource logger, PortLease<ChatterBus.IHost> lease = null)
    {
        settings = radioSettings ?? throw new ArgumentNullException(nameof(radioSettings));
        log = logger;
        chatterLease = lease;
        for (int i = 0; i < lastAired.Length; i++) lastAired[i] = float.NegativeInfinity;
        flight = new FlightNets(this, questions);
        voices = new ChatterVoices(logger, ((IChatterSettings)settings).DataRoot);
        ChatterAudio.Configure(settings.VolumeOf, () => settings.Effects);
        director.Ready = () => voices.Warm;
        director.ChannelEnabled = settings.Allows;
        VisorSound.AddVoiceProbe(VoiceSounding);
        Instance = this;
        director.Aired += OnAired;
        LoadPacks();
        MissionProfile.Changed += OnProfileChanged;
        ApplyProfile(MissionProfile.AllowsModule("chatter"));
    }

    private void OnProfileChanged() => ApplyProfile(MissionProfile.AllowsModule("chatter"));

    private void ApplyProfile(bool allow)
    {
        enabled = allow;
        if (Active == allow && (allow == ChatterBus.Active)) return;
        Active = allow;
        if (allow)
        {
            chatterLease?.Set(this);
            if (voices != null && settings != null && !Application.isBatchMode)
                voices.Select(((IChatterSettings)settings).VoicePacks, director.Library);
        }
        else
        {
            chatterLease?.Clear();
            Hush();
            questions.Reset();
            voices?.Deactivate();
        }
    }

    internal static bool Receiving
    {
        get
        {
            RadioManager radio = RadioManager.Active;
            return radio == null || radio.ReceiveMilitary;
        }
    }

    private bool PrepareReceiver()
    {
        if (!Active || !Receiving || RadioAftermath.Blocking) return false;
        director.Level = ((IChatterSettings)settings).Radio;
        return true;
    }

    public bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts) =>
        PrepareReceiver() && Wanted(director.Raise(Time.time, evt, speaker, key, facts), speaker, evt);

    // An accepted line starts loading its takes now so they are usually in memory by air time.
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

    private static bool Acked(bool taken, bool yes)
    {
        if (taken) VisorSound.Play(yes ? VisorClip.Yes : VisorClip.No);
        return taken;
    }

    private Action Guard(Action action) => action == null ? null : () =>
    {
        try { action(); }
        catch (Exception e) { log?.LogWarning("[Chatter] a radio answer failed: " + e.Message); }
    };

    public bool Scripted(in ChatterAired line)
    {
        if (!Active || !isActiveAndEnabled || Application.isBatchMode || DynamicMap.mapMaximized || RadioAftermath.Blocking) return false;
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


    public void Chime()
    {
        if (Active) ChatterAudio.Chime();
    }

    public int ChannelCount => Labels.Length;
    public string ChannelLabel(int i) => i >= 0 && i < Labels.Length ? Labels[i] : "";
    public bool ChannelEnabled(int i) => settings == null || settings.Allows((ChatterChannel)i);
    public void SetChannelEnabled(int i, bool on) { if (i >= 0 && i < Labels.Length) settings?.SetEnabled((ChatterChannel)i, on); }
    public float ChannelVolume(int i) => settings == null ? 1f : settings.VolumeOf((ChatterChannel)i);
    public void SetChannelVolume(int i, float v) { if (i >= 0 && i < Labels.Length) settings?.SetVolume((ChatterChannel)i, Mathf.Clamp01(v)); }
    public float SecondsSinceAired(int i) => i >= 0 && i < Labels.Length ? Time.time - lastAired[i] : float.PositiveInfinity;
    public bool EffectsEnabled => settings == null || settings.Effects;

    public ChatterDensity Density
    {
        get => settings == null ? ChatterDensity.Minimal : settings.Density;
        set { if (settings != null) settings.Density = value; }
    }

    public void ResetForScene()
    {
        int seed = UnityEngine.Random.Range(1, int.MaxValue);
        director.Reset(seed);
        voices?.NewMission(seed);
        questions.Reset();
        asks.Reset();
        stations.Clear();
        command.Reset();
        flight?.Reset();
        ChatterAudio.Reset();
        hasWaiting = false;
        waiting = default;
        for (int i = 0; i < lastAired.Length; i++) lastAired[i] = float.NegativeInfinity;
        enabled = Active;
        if (Active && voices != null && settings != null && !Application.isBatchMode)
            voices.Select(((IChatterSettings)settings).VoicePacks, director.Library);
        strip?.Clear();
        nextWorld = 0f;
        receiverWasOn = Receiving;
        aftermathRevision = -1;
        aftermathWasActive = RadioAftermath.Blocking;
        aftermathWasSilent = false;
    }

    private void OnDisable()
    {
        // A disabled module no longer ticks its world observers, so unsubscribe while their sources are still alive.
        command.Reset();
        flight?.Reset();
        asks.Reset();
        nextWorld = 0f;
        strip?.Clear();
        hasWaiting = false;
        waiting = default;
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
        Active = false;
        hasWaiting = false;
        waiting = default;
        MissionProfile.Changed -= OnProfileChanged;
        chatterLease?.Clear();
        chatterLease = null;
        VisorSound.RemoveVoiceProbe(VoiceSounding);
        director.Aired -= OnAired;
        command.Reset();
        flight?.Reset();
        voices?.Deactivate();
        ChatterAudio.Teardown();
        stations.Clear();
        warned.Clear();
        clip = null;
        packWords.Clear();
        packConditions = null;
        settings = null;
        log = null;
        if (ReferenceEquals(Instance, this)) Instance = null;
        strip?.Destroy();
        strip = null;
    }

    private void Update()
    {
        if (!Active || settings == null) return;
        IChatterSettings chatterSettings = settings;
        RadioAftermath.Advance(Time.time);
        voices.Tick();
        bool receive = true;
        master = chatterSettings.VoicePackVolume;
        RadioManager radio = RadioManager.Active;
        if (radio != null) { receive = radio.ReceiveMilitary; master *= radio.MilitaryVolume; }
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

        director.Level = receive && !RadioAftermath.Blocking ? chatterSettings.Radio : ChatterLevel.Off;
        director.Density = settings.Density;
        bool silent = RadioAftermath.Silent(Time.time);
        if (silent && !aftermathWasSilent) Hush();
        aftermathWasSilent = silent;
        if (RadioAftermath.Blocking)
        {
            if (receive && chatterSettings.Radio != ChatterLevel.Off && master > 0f &&
                RadioAftermath.TryEmergency(Time.time, voices.Warm, director.Busy(Time.time), out int stage))
                Emergency(chatterSettings.Radio, stage);
            if (receive) director.Tick(Time.time, canTalk);
            Deliver(receive);
            strip?.Question(false, 0f, 0f, "", "", null);
            strip?.Tick(GameAccess.TryGetLiveLocalAircraft(out _, allowEjected: true));
            return;
        }
        bool flying = GameAccess.TryGetLiveLocalAircraft(out Aircraft me, allowEjected: true);

        if (Time.time >= nextWorld)
        {
            nextWorld = Time.time + 2f;
            command.Tick(this, flying ? me : null);
            flight.Tick(flying ? me : null);
            if (flying)
            {
                ReadWorld(me, chatterSettings);
                asks.Tick(this, me);
                if (director.Unknown.Count > 0)
                    foreach (string evt in director.Unknown)
                        if (warned.Add(evt)) log?.LogWarning("[Chatter] no pack has the event '" + evt + "'; nothing is said for it.");
            }
        }
        if (receive) director.Tick(Time.time, canTalk);
        Deliver(receive);

        if (questions.Open && !MapTool.Typing())
        {
            // N changes orientation on the held chart. Other radio shortcuts remain usable.
            if (chatterSettings.AnswerDown(true) && !(settings.AnswerYes.Value.MainKey == KeyCode.N && MapTool.QuickMapOwnsInput))
                Acked(questions.Answer(Time.time, true), true);
            else if (chatterSettings.AnswerDown(false) && !(settings.AnswerNo.Value.MainKey == KeyCode.N && MapTool.QuickMapOwnsInput))
                Acked(questions.Answer(Time.time, false), false);
        }
        questions.Tick(Time.time);
        bool open = questions.Open;
        strip?.Question(open, questions.Until - Time.time, questions.Window, open ? chatterSettings.AnswerKey(true) : null, open ? chatterSettings.AnswerKey(false) : null,
            Time.time - questions.AnsweredAt < ChatterQuestions.EchoSeconds ? questions.LastAnswer : null);
        strip?.Tick(flying);
    }

    private void ReadWorld(Aircraft me, IChatterSettings chatterSettings)
    {
        bool night = false, rain = false;
        Vector3 at = me.GlobalPosition().AsVector3();
        if (WeatherState.TrySample(at.x, at.z, out WeatherViewSample sample))
        {
            night = sample.Night;
            rain = sample.Rain01 * (1f - Snow()) > 0.35f;
        }
        Set("night", night);
        Set("rain", rain);

        string conditions = chatterSettings.PackConditions ?? "";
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
        WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather
            ? Mathf.Clamp01(snap.Snow01) : 0f;

    private void Emergency(ChatterLevel level, int stage)
    {
        director.Level = level;
        try
        {
            if (stage == RadioAftermath.LaunchWarningStage)
            {
                ChatterSpeaker speaker = Station(ChatterNet.Command, "THEATER COMMAND");
                speaker.Character = "sa74-emergency";
                director.Raise(Time.time, "command.sa74.release", speaker,
                    "sa74-emergency:" + RadioAftermath.Revision + ":0");
                return;
            }

            // Staged 48s post-detonation panic/relay-collapse calls: radio key-up, filtered hiss, and broken carrier.
            string callsign, text;
            ChatterNet net;
            switch (stage)
            {
                case RadioAftermath.FlashReportStage:
                    net = ChatterNet.Awacs;
                    callsign = "OVERLORD";
                    text = "FLASH! BLINDING THERMAL PULSE — SENSORS SATURATED, CHECK INSTRUMENTS—";
                    break;
                case RadioAftermath.ShockInboundStage:
                    net = ChatterNet.Command;
                    callsign = "THEATER COMMAND";
                    text = "ALL STATIONS, SHOCK FRONT PROPAGATING — LOSING FORWARD RELAY NODES—";
                    break;
                default:
                    net = ChatterNet.Command;
                    callsign = "GUARD NET";
                    text = "MAYDAY — COMMS GRID COLLAPSING — FALL BACK TO GUARD— [CARRIER LOST]";
                    break;
            }
            ChatterSpeaker panicSpeaker = Station(net, callsign);
            director.Say(Time.time, panicSpeaker,
                "sa74-panic:" + RadioAftermath.Revision + ":" + stage, text, ChatterPriority.Emergency);
        }
        finally { director.Level = ChatterLevel.Off; }
    }

    private void Set(string condition, bool on)
    {
        if (on) director.Conditions.Add(condition); else director.Conditions.Remove(condition);
    }

    // A line whose clip is still loading waits up to ClipWaitSeconds (the director stays busy), then airs without it.
    private void OnAired(ChatterAired line)
    {
        // A line still waiting for its clip was already counted as aired: present it without audio so its subtitle,
        // log entry and question are not lost.
        if (hasWaiting) { hasWaiting = false; Air(waiting, false, false); }
        if (line.Cut) ChatterAudio.Stop();
        if (!line.Scripted && master > 0f && receiving && !voices.Resolve(line, out clip))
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
        bool ready = voices.Resolve(waiting, out clip);
        if (!ready && Time.time - waitingSince < ClipWaitSeconds) return;
        hasWaiting = false;
        Air(waiting, true);
    }

    // clip holds what OnAired or Deliver resolved for this line.
    private void Air(ChatterAired line, bool late, bool sound = true)
    {
        ChatterChannel channel = ChatterChannels.Of(line.Net, line.Character, line.Event);
        if (sound && !line.Scripted && master > 0f && receiving)
        {
            float spoken = ChatterAudio.Transmit(channel, clip, ChatterVoices.Pan(line.SpeakerId), line.Cut, line.Seconds,
                ChatterBusProfile.Strain(line.Event));
            if (spoken > 0f) line.Seconds = Mathf.Max(line.Seconds, spoken);
            if (spoken > 0f || late) director.Hold(Time.time, spoken > 0f ? spoken : line.Seconds);
        }
        clip = null;
        if ((int)channel < lastAired.Length) lastAired[(int)channel] = Time.time;

        if (questions.OnAired(line)) line.Seconds += ChatterQuestions.AnswerSeconds;
        if (strip == null && !Application.isBatchMode) strip = new ChatterStrip(transform);
        strip?.Show(line);

        CommandOverlayState.TacticalLog.Radio(
            ChatterChannels.Tag(channel) + " " + (line.Speaker ?? "").ToUpperInvariant() + ": " + line.Text);
    }

    private void LoadPacks()
    {
        director.Library.Clear();
        ArraySegment<string> names = AssetStore.WithPrefix(ResourcePrefix);
        int packs = 0;
        for (int i = 0; i < names.Count; i++)
        {
            string name = names.Array[names.Offset + i];
            if (!name.EndsWith(PackExtension, StringComparison.Ordinal)) continue;
            string text = AssetStore.Text(name, (int)MaxPackBytes);
            if (text != null) director.Library.Load(name.Substring(ResourcePrefix.Length), text);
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
