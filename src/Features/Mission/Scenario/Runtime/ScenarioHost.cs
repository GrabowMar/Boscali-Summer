using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Networking;
using BoscaliSummer.Core.Chatter;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Scenario;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Scenario.Configuration;
using BoscaliSummer.Features.Scenario.Presentation;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Scenario.Runtime
{
    internal sealed class ScenarioHost : MonoBehaviour, ISceneService, IScenarioStage, IScenarioWorld
    {
        private const float StartDelaySeconds = 1.5f, SettleSeconds = 2f;
        private const int MaxEarlyEvents = 256;

        private readonly List<KeyValuePair<TriggerKind, string>> early = new List<KeyValuePair<TriggerKind, string>>();
        private ScenarioLibrary library;
        private ScenarioSettings settings;
        private ManualLogSource log;
        private ScenarioStageView view;
        private ScenarioRunner runner;
        private ScenarioDef script;
        private Mission bound;
        private float boundAt, startedAt, changedAt;
        private bool started, joined, hadAircraft, airborne, collecting, choosing, ownJoin, replying;
        private float replyUntil;
        private const int MaxMusicBytes = 24 * 1024 * 1024, MaxVideoBytes = 160 * 1024 * 1024;
        private const float MusicFadeSeconds = 3.5f;
        private AudioSource music;
        private AudioClip musicClip;

        private readonly Dictionary<string, AudioClip> voiceClips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private AudioSource radio;

        private int voiceRound;
        private CancellationTokenSource voiceLifetime, musicLoad;
        private float musicVolume, musicFadeFrom = -1f, musicEndsAt;
        private int musicAsked;
        private GameplayUI.ActiveCanvas? hidden;

#if !PUBLIC_RELEASE
        private int linesSaid, heard;
        private int audioRequests;
        private string lastLine = "";

        internal static ScenarioHost Instance { get; private set; }

        internal Dictionary<string, object> Report()
        {
            int ready = 0;
            foreach (AudioClip clip in voiceClips.Values) if (clip != null) ready++;
            return new Dictionary<string, object>
            {
                ["ok"] = true, ["script"] = script?.Id ?? "", ["started"] = started ? 1 : 0, ["joined"] = joined ? 1 : 0,
                ["side"] = runner == null ? "" : runner.Side.ToString(), ["airborne"] = airborne ? 1 : 0,
                ["lines_said"] = linesSaid, ["last_line"] = lastLine,
                ["objective_events"] = heard, ["flags"] = runner == null ? "" : string.Join(",", runner.Flags),
                ["finished"] = runner != null && runner.Finished ? 1 : 0, ["idle"] = runner != null && runner.Idle ? 1 : 0, ["video_playing"] = view != null && view.VideoPlaying ? 1 : 0,
                ["music_playing"] = music != null && music.isPlaying ? 1 : 0, ["game_music_muted"] = gameMusicMuted ? 1 : 0,
                ["flight_controls_enabled"] = GameManager.flightControlsEnabled ? 1 : 0,
                ["join_menu_open"] = NuclearOption.UI.LeaderboardMenu.IsOpen() ? 1 : 0,
                ["host_enabled"] = enabled ? 1 : 0, ["audio_requests"] = audioRequests,
                ["voice_clips"] = voiceClips.Count, ["voice_clips_ready"] = ready,
                ["unitask_player_loop"] = PlayerLoopHelper.IsInjectedUniTaskPlayerLoop() ? 1 : 0
            };
        }
#endif

        private Func<Mission, ScenarioDef> scriptOf;

        internal void Configure(ScenarioLibrary scripts, Func<Mission, ScenarioDef> resolve, ScenarioSettings configuration, ManualLogSource logger)
        {
            scriptOf = resolve;
#if !PUBLIC_RELEASE
            Instance = this;
#endif
            library = scripts;
            settings = configuration;
            log = logger;
            MissionProfile.Preparing += Listen;
        }

        private void Listen()
        {
            early.Clear();
            collecting = true;
            MissionManager.onObjectiveStarted -= ObjectiveStarted;
            MissionManager.onObjectiveComplete -= ObjectiveDone;
            MissionManager.onObjectiveStarted += ObjectiveStarted;
            MissionManager.onObjectiveComplete += ObjectiveDone;
        }

        private void ObjectiveStarted(Objective objective) => Heard(TriggerKind.Started, objective);
        private void ObjectiveDone(Objective objective) => Heard(TriggerKind.Done, objective);

        private void Heard(TriggerKind kind, Objective objective)
        {
            string name = objective?.SavedObjective?.UniqueName;
            if (name == null) return;
#if !PUBLIC_RELEASE
            heard++;
#endif
            if (runner != null) runner.Raise(kind, name);
            else if (collecting && early.Count < MaxEarlyEvents) early.Add(new KeyValuePair<TriggerKind, string>(kind, name));
        }

        private void Update()
        {
            if (library == null) return;
            Mission mission = MissionManager.IsRunning ? MissionManager.CurrentMission : null;
            if (!ReferenceEquals(mission, bound)) Bind(mission);
            if (runner == null) return;

            float now = Time.time;
            if (!started)
            {
                if (now - boundAt < StartDelaySeconds || SceneSingleton<CameraStateManager>.i == null || SceneSingleton<GameplayUI>.i == null) return;
                started = true;
                startedAt = now;
                runner.Raise(TriggerKind.Start);
            }
            Watch(now);
            if (GameAccess.IsServer()) FlightOrders().Tick(now);

            if (ownJoin && !joined) HideGameUi();
            if (view.VideoPlaying)
            {
                HideGameUi();
                if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Escape)) view.StopVideo();
            }
            if (choosing)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) Enlist(ScenarioSide.Bdf);
                else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) Enlist(ScenarioSide.Pala);
            }
            if (replying)
            {
                if (Input.GetKeyDown(KeyCode.Y) || Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1) || now >= replyUntil) Answered(true);
                else if (Input.GetKeyDown(KeyCode.N) || Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) Answered(false);
            }
            runner.TextSpeed = settings.TextSpeed.Value;
            runner.Tick(now - startedAt);
            if (ace != null) view.AceHealth(Health(ace));

            if (!script.GameMusic) QuietGameMusic();
            if (music == null || musicClip == null) return;

            if (music.isPlaying) MuteGameMusic(true);

            else if (Time.unscaledTime >= musicEndsAt) { StopMusic(); return; }
            if (musicFadeFrom < 0f)
            {
                music.volume = musicVolume;
                return;
            }
            float faded = (Time.unscaledTime - musicFadeFrom) / MusicFadeSeconds;
            music.volume = musicVolume * Mathf.Clamp01(1f - faded);
            if (faded >= 1f) StopMusic();
        }

        private void Bind(Mission mission)
        {
            Unbind();
            bound = mission;
            if (mission == null) return;
            script = scriptOf(mission);
            if (script == null)
                foreach (ScenarioDef named in library.Scripts)
                    if (named.Title == mission.Name)
                        log?.LogWarning("[Scenario] the mission '" + mission.Name + "' was loaded from the group '" +
                            (mission.LoadKey.HasValue && mission.LoadKey.Value.Group != null ? mission.LoadKey.Value.Group.Name : "?") +
                            "' and is not the scripted one: start the scripted mission from its own group '" + named.Group + "'.");

            collecting = false;
            if (script == null) { early.Clear(); return; }
            ScenarioDef running = script;
            runner = new ScenarioRunner(running, this, flag => library.Progress.Has(running.Saga, flag)) { World = this };
            voiceLifetime = new CancellationTokenSource();
            foreach (KeyValuePair<TriggerKind, string> heard in early) runner.Raise(heard.Key, heard.Value);

            Listen();
            collecting = false;
            view = ScenarioStageView.Create(transform);
            boundAt = Time.time;
            started = joined = hadAircraft = airborne = choosing = ownJoin = replying = false;
            var recordings = new List<string>();
            foreach (ScenarioBeat beat in running.Beats)
                foreach (ScenarioAction action in beat.Actions)
                {
                    if (action.Kind == ActionKind.Enlist || action.Kind == ActionKind.Choose) ownJoin = true;
                    foreach (string recording in new[] { action.Voice, action.ParagonVoice, action.RenegadeVoice })
                        if (recording != null && !voiceClips.ContainsKey(recording))
                        {
                            voiceClips[recording] = null;
                            recordings.Add(recording);
                        }
                }

            if (recordings.Count > 0) LoadVoices(recordings, voiceRound, voiceLifetime.Token).Forget();
            log?.LogInfo("[Scenario] '" + running.Id + "' is running: " + running.Beats.Count + " beat(s).");
            if (running.Contract != ScenarioSide.Any)
                log?.LogInfo("[Scenario] contract " + running.Contract + ": not yet acted on; the script's peace lines decide who fights whom.");
        }

        private void Unbind()
        {
            voiceRound++;
            CancelAudio(ref voiceLifetime);
            ShowGameUi();
            if (script != null && ModuleServices.TryGet(out IChatter chatter)) chatter.EndScripted();
            runner = null;
            script = null;
            bound = null;
            named.Clear();
            seen.Clear();
            fullHealth.Clear();
            flightOrders?.Clear();
            ace = null;
            flown = null;
            if (view != null) Destroy(view.gameObject);
            view = null;
            StopMusic();
            ReleaseGameMusic();
            if (radio != null) { radio.Stop(); radio.clip = null; }
            foreach (AudioClip clip in voiceClips.Values)
                if (clip != null) Destroy(clip);
            voiceClips.Clear();
        }

        public void Music(string file, float volume, bool loop)
        {
            CancelAudio(ref musicLoad);
            int asked = ++musicAsked;
            if (file == null)
            {
                if (music != null && music.isPlaying && musicFadeFrom < 0f) musicFadeFrom = Time.unscaledTime;
                return;
            }
            musicLoad = new CancellationTokenSource();
            PlayMusic(file, volume, asked, loop, musicLoad.Token).Forget();
        }

        private static void CancelAudio(ref CancellationTokenSource source)
        {
            CancellationTokenSource pending = source;
            source = null;
            if (pending == null) return;
            pending.Cancel();
            pending.Dispose();
        }

        private bool gameMusicMuted;
        private readonly List<AudioSource> quieted = new List<AudioSource>();
        private float nextQuiet;

        private void QuietGameMusic()
        {
            if (Time.unscaledTime < nextQuiet || SoundManager.i == null) return;

            nextQuiet = Time.unscaledTime + 1f;
            UnityEngine.Audio.AudioMixerGroup channel = SoundManager.i.MusicMixer;
            foreach (AudioSource source in FindObjectsOfType<AudioSource>())
            {
                if (source == music || source.mute) continue;
                if (source.outputAudioMixerGroup != channel && (MusicManager.i == null || source != GameAccess.GetCurrentMusicSource(MusicManager.i) &&
                    source != GameAccess.GetFadeMusicSource(MusicManager.i))) continue;
                source.mute = true;
                quieted.Add(source);
            }
        }

        private void ReleaseGameMusic()
        {
            foreach (AudioSource source in quieted)
                if (source != null) source.mute = false;
            quieted.Clear();
        }

        private void MuteGameMusic(bool mute)
        {
            if (gameMusicMuted == mute || SoundManager.i == null || MusicManager.i == null) return;
            gameMusicMuted = mute;
            AudioSource now = GameAccess.GetCurrentMusicSource(MusicManager.i), next = GameAccess.GetFadeMusicSource(MusicManager.i);
            if (now != null) now.mute = mute;
            if (next != null) next.mute = mute;
        }

        private void StopMusic()
        {
            CancelAudio(ref musicLoad);

            if (script == null || script.GameMusic) MuteGameMusic(false);
            musicAsked++;
            musicFadeFrom = -1f;
            if (music != null) { music.Stop(); music.clip = null; }
            if (musicClip != null) Destroy(musicClip);
            musicClip = null;
        }

        private string MusicFile(string file, int limit = MaxMusicBytes)
        {
            string own = Path.Combine(library.Folder, file);
            if (File.Exists(own)) return new FileInfo(own).Length <= limit ? own : null;
            byte[] bytes = EmbeddedResources.ReadAll(typeof(ScenarioHost).Assembly, "BoscaliSummer.Scenario." + file, limit);
            if (bytes == null) return null;
            string folder = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer");
            string cached = Path.Combine(folder, file);
            if (File.Exists(cached) && new FileInfo(cached).Length == bytes.Length) return cached;
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(cached, bytes);
            return cached;
        }

        private async UniTask LoadVoices(List<string> files, int round, CancellationToken token)
        {
            try
            {
                foreach (string file in files)
                {
                    if (round != voiceRound || token.IsCancellationRequested) return;
                    await LoadVoice(file, round, token);
                    await UniTask.NextFrame(token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private async UniTask LoadVoice(string file, int round, CancellationToken token)
        {
            AudioClip clip = null;
            try
            {
                clip = await LoadAudio(file, "voice", token);
                if (clip == null) return;

                if (token.IsCancellationRequested || this == null || runner == null || round != voiceRound || !voiceClips.ContainsKey(file)) return;
                Level(clip, VoiceLevel);
                voiceClips[file] = clip;
                clip = null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { log?.LogWarning("[Scenario] voice '" + file + "' could not be loaded: " + error.Message); }
            finally { if (clip != null) Destroy(clip); }
        }

        private async UniTask<AudioClip> LoadAudio(string file, string kind, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string path = null;
            try { path = MusicFile(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (path == null) { log?.LogWarning("[Scenario] " + kind + " '" + file + "' could not be read."); return null; }
            AudioType type = file.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? AudioType.OGGVORBIS : AudioType.MPEG;
            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type))
            {
#if !PUBLIC_RELEASE
                audioRequests++;
#endif
                try
                {
                    await request.SendWebRequest().WithCancellation(token);
                    AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                    if (clip == null || clip.samples <= 0)
                    {
                        if (clip != null) Destroy(clip);
                        log?.LogWarning("[Scenario] " + kind + " '" + file + "' could not be decoded.");
                        return null;
                    }
                    return clip;
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        AudioClip discarded = DownloadHandlerAudioClip.GetContent(request);
                        if (discarded != null) Destroy(discarded);
                    }
                    throw new OperationCanceledException(token);
                }
                catch (UnityWebRequestException) when (!token.IsCancellationRequested)
                {
                    log?.LogWarning("[Scenario] " + kind + " '" + file + "' could not be decoded.");
                    return null;
                }
                finally
                {
#if !PUBLIC_RELEASE
                    audioRequests--;
#endif
                }
            }
        }

        private const float VoiceLevel = 0.17f, MusicLevel = 0.085f;

        private static void Level(AudioClip clip, float target)
        {
            var samples = new float[clip.samples * clip.channels];
            if (samples.Length == 0 || !clip.GetData(samples, 0)) return;
            double sum = 0;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            float rms = (float)Math.Sqrt(sum / samples.Length);
            if (rms < 1e-4f) return;
            float gain = Mathf.Clamp(target / rms, 0.1f, 8f);
            const float Knee = 0.8f;
            for (int i = 0; i < samples.Length; i++)
            {
                float x = samples[i] * gain, a = Math.Abs(x);
                if (a > Knee) x = Math.Sign(x) * (Knee + (1f - Knee) * (float)Math.Tanh((a - Knee) / (1f - Knee)));
                samples[i] = x;
            }
            clip.SetData(samples, 0);
        }

        private async UniTask PlayMusic(string file, float volume, int asked, bool loop, CancellationToken token)
        {
            AudioClip clip = null;
            try
            {
                clip = await LoadAudio(file, "music", token);
                if (clip == null) return;

                if (token.IsCancellationRequested || this == null || asked != musicAsked || runner == null) return;
                Level(clip, MusicLevel);
                if (music == null)
                {
                    music = gameObject.AddComponent<AudioSource>();
                    music.playOnAwake = false;
                    music.spatialBlend = 0f;
                    music.priority = 0;
                    music.ignoreListenerPause = true;
                }
                if (musicClip != null) Destroy(musicClip);
                musicClip = clip;
                musicVolume = volume;
                musicFadeFrom = -1f;
                music.clip = clip;
                music.volume = volume;
                music.loop = loop;
                music.Play();
                musicEndsAt = loop ? float.MaxValue : Time.unscaledTime + clip.length;
                log?.LogInfo("[Scenario] music '" + file + "' playing, " + clip.length.ToString("0") + " s.");
                clip = null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { log?.LogWarning("[Scenario] music '" + file + "' could not be loaded: " + error.Message); }
            finally { if (clip != null) Destroy(clip); }
        }

        private void Watch(float now)
        {
            if (!joined && GameAccess.TryGetLocalFaction(out FactionHQ hq))
            {
                int faction = PortraitFactions.Of(hq);
                string name = hq.faction != null ? hq.faction.factionName : null;
                ScenarioSide side = name == SideNames.Pmc ? ScenarioSide.Pmc : name == SideNames.Pirates ? ScenarioSide.Pirates
                    : faction == 0 ? ScenarioSide.Bdf : faction == 1 ? ScenarioSide.Pala : ScenarioSide.Any;
                if (side != ScenarioSide.Any)
                {
                    joined = true;
                    runner.Side = side;
                    runner.Raise(TriggerKind.Join);
                }
            }
            bool flying = GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled;
            if (flying && !hadAircraft)
            {
                runner.Raise(TriggerKind.Spawn);
                airborne = false;
                changedAt = now;
            }
            hadAircraft = flying;

            if (flying) flown = own;
            else if (flown != null)
            {
                if (flown.disabled) runner.Raise(TriggerKind.Down);
                flown = null;
            }
            if (!flying) return;

            if (own.IsLanded() == !airborne) { changedAt = now; return; }
            if (now - changedAt < SettleSeconds) return;
            airborne = !airborne;
            changedAt = now;
            runner.Raise(airborne ? TriggerKind.Airborne : TriggerKind.Landed);
        }

        public bool Waiting => choosing || replying || (view != null && view.VideoPlaying);

        public void Reply(string prompt, string paragon, string renegade, float timeout)
        {
            replying = true;
            replyUntil = Time.time + timeout;
            view.Reply(prompt, paragon, renegade, Time.time, replyUntil);
        }

        private void Answered(bool paragon)
        {
            replying = false;
            view.Reply(null, null, null, 0f, 0f);
            runner.Answer(paragon);
        }

        public void Leave()
        {
            if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player.Aircraft == null) return;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null || !spawner.IsServer) return;
            Aircraft aircraft = player.Aircraft;
            if (aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                    if (pilot != null && !(pilot.currentState is PilotPlayerState)) pilot.SwitchState(null);
            player.RemoveAircraft(aircraft);
            Mirage.ServerObjectManager objects = GameAccess.NetworkManagerOrNull?.ServerObjectManager;
            if (objects != null && aircraft.Identity != null) objects.Destroy(aircraft.Identity, !aircraft.Identity.IsSceneObject);
            else Destroy(aircraft.gameObject);
            log?.LogInfo("[Scenario] the pilot's aircraft was removed.");
        }

        private ScenarioOrders flightOrders;

        private ScenarioOrders FlightOrders() => flightOrders ?? (flightOrders = new ScenarioOrders(name => Named(name), ScriptedAircraft));

        private IEnumerable<string> ScriptedAircraft()
        {
            if (script != null)
                foreach (ScenarioUnit unit in script.Units)
                    if (unit.Kind == "aircraft") yield return unit.Name;
        }

        public void Orders(string unit, string order, string target, float x, float z, float radius)
        {
            if (GameAccess.IsServer()) FlightOrders().Give(unit, order, target, x, z, radius);
        }

        public void Video(string file)
        {
            string path = null;
            try { path = MusicFile(file, MaxVideoBytes); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (path == null) { log?.LogWarning("[Scenario] video '" + file + "' could not be read."); return; }
            view.PlayVideo(path, why => log?.LogWarning("[Scenario] video '" + file + "': " + why));
        }

        public void Choose()
        {
            if (joined) return;
            choosing = true;
            view.Card("Choose your contract", "Press 1 to fly for the Republic.     Press 2 to fly for PALA.", 100000f);
        }

        public void Seat(string aircraft, float x, float y, float z, float heading, float speed)
        {
            if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player.HQ == null || player.Aircraft != null) return;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null || !spawner.IsServer || Encyclopedia.i == null) return;
            AircraftDefinition type = null;
            foreach (AircraftDefinition known in Encyclopedia.i.aircraft)
                if (known != null && known.unitPrefab != null && string.Equals(known.unitName, aircraft, StringComparison.OrdinalIgnoreCase)) type = known;
            if (type == null) { log?.LogWarning("[Scenario] no aircraft is called '" + aircraft + "'."); return; }
            Loadout loadout = null;
            float fuel = 1f;
            StandardLoadout[] standard = type.aircraftParameters != null ? type.aircraftParameters.StandardLoadouts : null;
            if (standard != null)
                foreach (StandardLoadout option in standard)
                    if (option != null && !option.disabled && option.loadout != null) { loadout = option.loadout; fuel = option.FuelRatio > 0f ? option.FuelRatio : 1f; break; }
            Quaternion rotation = Quaternion.Euler(0f, heading, 0f);
            spawner.SpawnAircraft(player, type.unitPrefab, loadout, fuel, default, new GlobalPosition(x, y, z), rotation, rotation * Vector3.forward * speed, null,
                player.HQ, "Scenario_pilot_" + player.NetId, 0.5f, 0.5f);
            log?.LogInfo("[Scenario] the pilot is seated in a " + type.unitName + ".");
        }

        public void Enlist(ScenarioSide side)
        {
            if (choosing) view.Card(null, null, 0.01f);
            choosing = false;
            if (joined || !GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player)) return;
            FactionHQ wanted = null;
            if (side == ScenarioSide.Pmc)
            {
                if (!GameAccess.IsServer()) { GiveBackJoin("PMC contracts are single-player for now: host this mission to fly it."); return; }
                wanted = FactionRegistry.HqFromName(SideNames.Pmc);
            }
            else
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                    if (PortraitFactions.Of(hq) == (side == ScenarioSide.Bdf ? 0 : 1)) wanted = hq;
            if (wanted == null)
            {
                log?.LogWarning("[Scenario] this mission has no " + side + " side to join.");
                GiveBackJoin("This mission has no " + side + " side to join.");
                return;
            }
            player.SetFaction(wanted);
            if (SceneSingleton<DynamicMap>.i != null) SceneSingleton<DynamicMap>.i.SetFaction(wanted);
            hidden = null;
            NuclearOption.UI.LeaderboardMenu menu = FindObjectOfType<NuclearOption.UI.LeaderboardMenu>();
            if (menu != null) menu.Close();
            else if (SceneSingleton<GameplayUI>.i != null) SceneSingleton<GameplayUI>.i.CloseJoinMenu();

            GameManager.flightControlsEnabled = true;
        }

        private void GiveBackJoin(string why)
        {
            ownJoin = false;
            ShowGameUi();
            view.Card("No contract", why, 8f);
        }

        public float Say(ScenarioCast cast, string text, float seconds, string recording)
        {
            AudioClip clip = null;
            if (recording != null && (!voiceClips.TryGetValue(recording, out clip) || clip == null))
                log?.LogWarning("[Scenario] voice '" + recording + "' was not loaded in time; the line goes out unvoiced.");
            if (clip != null) seconds = Mathf.Max(seconds, clip.length + 0.3f);
            ChatterNet net = Net(cast.Net);
            var line = new ChatterAired
            {
                Net = net, Priority = ChatterPriority.Tactical, Speaker = cast.Callsign, SpeakerId = "scenario:" + cast.Id,
                Role = cast.Role, Event = "scenario", Text = text, Seconds = seconds, Scripted = true
            };
            ModuleServices.TryGet(out IChatter chatter);

            bool inComms = !Waiting && chatter != null && chatter.Scripted(line);
            if (inComms) view.HideDialogue();
            else view.Say(cast.Callsign, cast.Role, Tint(net), text, seconds);
#if !PUBLIC_RELEASE
            linesSaid++;
            lastLine = cast.Callsign + ": " + text;
#endif
            if (clip != null) Transmit(clip);
            if (inComms) return seconds;
            if (clip == null && GameAssets.i != null && GameAssets.i.radioStatic != null) SoundManager.PlayInterfaceOneShot(GameAssets.i.radioStatic);

            if (chatter?.Director != null) chatter.Director.Scripted(chatter.Now, line, present: false);
            return seconds;
        }

        private void Transmit(AudioClip clip)
        {
            if (radio == null)
            {
                var holder = new GameObject("ScenarioRadio");
                holder.transform.SetParent(transform, false);
                radio = holder.AddComponent<AudioSource>();
                radio.playOnAwake = false;
                radio.spatialBlend = 0f;
                radio.priority = 0;
                holder.AddComponent<AudioHighPassFilter>().cutoffFrequency = 320f;
                holder.AddComponent<AudioLowPassFilter>().cutoffFrequency = 3800f;
                holder.AddComponent<AudioDistortionFilter>().distortionLevel = 0.32f;
            }
            if (GameAssets.i != null && GameAssets.i.radioStatic != null) SoundManager.PlayInterfaceOneShot(GameAssets.i.radioStatic);
            radio.Stop();
            radio.clip = clip;
            radio.volume = 1f;
            radio.PlayDelayed(0.15f);
        }

        public void Card(string title, string text, float seconds) => view.Card(title, text, seconds);

        public void Hint(string text, float seconds)
        {
            if (!Waiting && ModuleServices.TryGet(out IHudBoard board) && board != null) board.Notice("task", HudTone.Caution, text);
            else view.Hint(text, seconds);
        }

        public void Dip() => view.Dip();

        public void Sky(string name)
        {
            if (!GameAccess.IsServer()) return;
            if (ModuleServices.TryGet(out IWeatherDirector weather))
            {
                if (name == "clear") weather.Resume();
                else if (!weather.Hold(name)) log?.LogInfo("[Scenario] the weather did not take the sky '" + name + "'.");
                return;
            }

            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level == null) return;
            float mission = MissionManager.CurrentMission?.environment?.weatherIntensity ?? 0.2f;
            level.Networkconditions = name == "clear" ? mission : name == "fog" || name == "wave" ? 0.5f : 0.9f;
        }

        public void Clock(float hour)
        {
            if (GameAccess.IsServer() && NetworkSceneSingleton<LevelInfo>.i != null) NetworkSceneSingleton<LevelInfo>.i.SetTimeOfDay(hour);
        }

        public void Remember(string flag)
        {
            if (script != null && library.Progress.Set(script.Saga, flag)) library.SaveProgress();
        }

        public void Finish()
        {
            if (script == null || !library.Progress.MarkDone(script.Id)) return;
            library.SaveProgress();
            log?.LogInfo("[Scenario] '" + script.Id + "' finished.");
        }

        public void Objectives(ActionKind verb, string[] names)
        {
            if (!GameAccess.IsServer() || MissionManager.Runner == null || MissionManager.Objectives == null) return;
            foreach (string name in names)
            {
                Objective found = null;
                foreach (Objective objective in MissionManager.Objectives.AllObjectives)
                    if (objective?.SavedObjective?.UniqueName == name) found = objective;
                if (found == null) { log?.LogWarning("[Scenario] the mission has no objective '" + name + "'."); continue; }
                if (verb == ActionKind.Complete) MissionManager.Runner.CompleteObjective(found);
                else if (verb == ActionKind.Cancel) MissionManager.Runner.StopObjective(found);
                else if (StartObjective != null) StartObjective.Invoke(MissionManager.Runner, new object[] { found, true });
                else log?.LogWarning("[Scenario] MissionRunner.StartObjective is gone: 'start' does nothing.");
            }
        }

        private static readonly MethodInfo StartObjective = AccessTools.Method(typeof(MissionRunner), "StartObjective");

        public void Countdown(string label, float seconds) => view.Countdown(label, Time.time + seconds);

        private string ace;

        public void Ace(string unit, string callsign, string line)
        {
            ace = unit;
            view.Ace(unit == null ? null : callsign, line);
        }

        private readonly Dictionary<string, Unit> named = new Dictionary<string, Unit>(StringComparer.Ordinal);
        private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> fullHealth = new Dictionary<string, float>(StringComparer.Ordinal);
        private Aircraft flown;

        private Unit Named(string name)
        {
            if (named.TryGetValue(name, out Unit unit) && unit != null) return unit;

            foreach (Unit candidate in UnitRegistry.allUnits)
                if (candidate != null && (candidate.UniqueName == name || candidate.NetworkUniqueName == name))
                {
                    named[name] = candidate;
                    seen.Add(name);
                    return candidate;
                }
            return null;
        }

        public bool Destroyed(string name)
        {
            Unit unit = Named(name);

            return unit != null ? unit.disabled : seen.Contains(name);
        }

        public float Health(string name)
        {
            Unit unit = Named(name);
            if (unit == null) return seen.Contains(name) ? 0f : -1f;
            if (unit.disabled) return 0f;
            float hp = 0f;
            List<UnitPart> parts = unit.partLookup;
            if (parts != null)
                foreach (UnitPart part in parts)
                    if (part != null && !part.IsDetached()) hp += Mathf.Max(0f, part.hitPoints);

            if (!fullHealth.TryGetValue(name, out float full) || full <= 0f) fullHealth[name] = full = hp;
            return full > 0f ? Mathf.Clamp01(hp / full) : 1f;
        }

        public float Height => GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled ? own.radarAlt : float.NaN;

        public bool Near(float x, float z, float range)
        {
            if (!GameManager.GetLocalAircraft(out Aircraft own) || own == null || own.disabled) return false;
            GlobalPosition at = own.GlobalPosition();
            float dx = at.x - x, dz = at.z - z;
            return dx * dx + dz * dz <= range * range;
        }

        private void HideGameUi()
        {
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            if (ui == null) return;
            if (ui.menuCanvas != null && ui.menuCanvas.enabled) { ui.menuCanvas.enabled = false; hidden = GameplayUI.ActiveCanvas.Menu; }
            if (ui.gameplayCanvas != null && ui.gameplayCanvas.enabled) { ui.gameplayCanvas.enabled = false; hidden = GameplayUI.ActiveCanvas.Gameplay; }
        }

        private void ShowGameUi()
        {
            if (!hidden.HasValue) return;
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            if (ui != null && ui.menuCanvas != null && ui.gameplayCanvas != null && !ui.menuCanvas.enabled && !ui.gameplayCanvas.enabled)
                ui.SetActiveCanvas(hidden.Value);
            hidden = null;
        }

        private static ChatterNet Net(string net)
        {
            switch (net)
            {
                case "awacs": return ChatterNet.Awacs;
                case "tower": return ChatterNet.Tower;
                case "wing": return ChatterNet.Wing;
                case "enemy": return ChatterNet.Enemy;
                default: return ChatterNet.Command;
            }
        }

        private static Color Tint(ChatterNet net)
        {
            switch (net)
            {
                case ChatterNet.Awacs: return AvTheme.RailInfo;
                case ChatterNet.Tower: return AvTheme.Friendly;
                case ChatterNet.Wing: return AvTheme.Selected;
                case ChatterNet.Enemy: return AvTheme.Hostile;
                default: return AvTheme.Accent;
            }
        }

        public void ResetForScene() => Unbind();

        private void OnDisable() => Unbind();

        private void OnDestroy()
        {
#if !PUBLIC_RELEASE
            if (ReferenceEquals(Instance, this)) Instance = null;
#endif
            MissionProfile.Preparing -= Listen;
            MissionManager.onObjectiveStarted -= ObjectiveStarted;
            MissionManager.onObjectiveComplete -= ObjectiveDone;
            Unbind();
        }
    }
}
