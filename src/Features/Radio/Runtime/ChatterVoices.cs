using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Networking;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

// Voice packs: indexed off the main thread once per selection, clips loaded lazily (up to 8 requests in flight) and kept
// across scenes. Word banks and the clips of the most urgent events pre-warm; everything else loads on first Raise.
internal sealed class ChatterVoices
{
    private const int MaxPacks = 8, MaxClipsPerPack = 1024, MaxInFlight = 8, PrewarmEvents = 64;
    private const byte Idle = 0, Queued = 1, Loaded = 2, Failed = 3;

    private const string BuiltInPrefix = "BoscaliSummer.ChatterVoices.";
    private const string BuiltInBundle = "BoscaliSummer.ChatterVoices.voices.bundle";
    private const int MaxBuiltInBundleBytes = 32 * 1024 * 1024;
    private static readonly object BuiltInFoldersGate = new object();
    private static List<string> builtInFolders;
    private const long MaxFileBytes = 16L * 1024 * 1024, MaxDecodedBytes = 128L * 1024 * 1024;
    private const float MaxClipSeconds = 20f;

    private sealed class Pack
    {
        public string Name, Net = "wing", Character;
        public bool BuiltIn;
        public bool FromBundle;
        public readonly List<string> Personas = new List<string>();
        public readonly List<string> Files = new List<string>();
        public AudioClip[] Clips;
        public byte[] State;
        public readonly Dictionary<string, List<int>> Exact = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<int>> Fallback = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Turn = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    private readonly struct Load
    {
        public readonly Pack Pack;
        public readonly int File;
        public readonly UnityWebRequest Request;
        public Load(Pack pack, int file, UnityWebRequest request) { Pack = pack; File = file; Request = request; }
    }

    private readonly List<Pack> packs = new List<Pack>();
    // Speakers are reused on respawn and network changes. A cached miss on one
    // net must never mute a later speaker on another.
    private readonly Dictionary<(string, ChatterNet, string, string), Pack> assigned =
        new Dictionary<(string, ChatterNet, string, string), Pack>();
    private readonly List<Pack> scratch = new List<Pack>();
    private readonly Queue<(Pack Pack, int File)> queue = new Queue<(Pack, int)>();
    private readonly List<Load> loads = new List<Load>();
    private readonly ManualLogSource log;
    private readonly string dataRoot;
    private AssetBundle voicesBundle;
    private Task<List<Pack>> preparation;
    private CancellationTokenSource preparationCancellation;
    private ChatterLibrary library;
    private string selection;
    private bool active, warmed;
    private float warmBy;
    private const float WarmSeconds = 3f;
    private long decodedBytes;

    public ChatterVoices(ManualLogSource logger, string dataRoot)
    {
        log = logger;
        this.dataRoot = dataRoot;
    }

    private IEnumerable<string> Roots()
    {
        yield return Path.Combine(Paths.ConfigPath, "BoscaliSummer", "voicepacks");
        yield return Path.Combine(dataRoot, "voicepacks");
        yield return Path.Combine(Paths.PluginPath, "WSOYappinator", "audio");
        yield return Path.Combine(Paths.PluginPath, "WSO Yappinator", "audio");
    }

    internal bool Sounding => ChatterAudio.Sounding;
    internal bool Loading => preparation != null || decodedBytes < MaxDecodedBytes && (loads.Count > 0 || queue.Count > 0);

    // The director waits for voices only during the very first warm-up, and never longer than WarmSeconds.
    internal bool Warm => warmed || !active || Time.realtimeSinceStartup > warmBy;

    // Indexes the packs once per selection; clips already loaded survive scene changes.
    public void Select(string selected, ChatterLibrary chatter)
    {
        selected ??= "";
        if (active && selected == selection) return;
        Deactivate();
        active = true;
        warmBy = Time.realtimeSinceStartup + WarmSeconds;
        selection = selected;
        library = chatter;
        // Snapshot Unity AssetBundle names and pack.txt strings on the main thread before indexing off-thread.
        voicesBundle = AssetStore.Bundle(BuiltInBundle, MaxBuiltInBundleBytes);
        string[] bundleAssets = voicesBundle != null ? voicesBundle.GetAllAssetNames() : null;
        Dictionary<string, string> bundleManifests = bundleAssets != null && bundleAssets.Length > 0 ? SnapshotBuiltInManifests() : null;
        preparationCancellation = new CancellationTokenSource();
        CancellationToken cancellation = preparationCancellation.Token;
        preparation = Task.Run(() => Prepare(selected, chatter, bundleAssets, bundleManifests, cancellation), cancellation);
    }

    private static Dictionary<string, string> SnapshotBuiltInManifests()
    {
        var manifests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ArraySegment<string> names = AssetStore.WithPrefix(BuiltInPrefix);
        for (int i = 0; i < names.Count; i++)
        {
            string name = names.Array[names.Offset + i];
            string[] parts = name.Substring(BuiltInPrefix.Length).Split('\\', '/');
            if (parts.Length != 2 || !string.Equals(parts[1], "pack.txt", StringComparison.OrdinalIgnoreCase)) continue;
            string text = AssetStore.Text(name, 4096);
            if (!string.IsNullOrEmpty(text)) manifests[parts[0]] = text;
        }
        return manifests;
    }

    private List<Pack> Prepare(string selected, ChatterLibrary chatter, string[] bundleAssets,
        Dictionary<string, string> bundleManifests, CancellationToken cancellation)
    {
        var prepared = new List<Pack>();
        if (bundleAssets != null && bundleAssets.Length > 0)
        {
            IndexBundlePacks(prepared, bundleAssets, bundleManifests, chatter, cancellation);
        }
        else
        {
            foreach (string folder in BuiltInFolders())
            {
                if (cancellation.IsCancellationRequested) return prepared;
                try { Index(prepared, folder, Path.GetFileName(folder), chatter, true); }
                catch (Exception e) { log?.LogWarning("[Chatter] built-in voices unavailable: " + e.Message); }
            }
        }
        int builtIn = prepared.Count;
        foreach (string raw in selected.Split(','))
        {
            if (cancellation.IsCancellationRequested) return prepared;
            string name = raw.Trim();
            if (name.Length == 0 || prepared.Count - builtIn >= MaxPacks) continue;
            try
            {
                string folder = Find(name);
                if (folder == null) log?.LogWarning("[Chatter] voice pack not found: " + name);
                else Index(prepared, folder, name, chatter, false);
            }
            catch (Exception e) { log?.LogWarning("[Chatter] voice pack unavailable: " + name + ": " + e.Message); }
        }
        return prepared;
    }

    private List<string> BuiltInFolders()
    {
        lock (BuiltInFoldersGate) return builtInFolders ??= UnpackBuiltIn();
    }

    // Writes the shipped clips to the BepInEx cache. A change of the asset containers re-checks each file by length and a 64-bit hash
    // kept in index.txt, so unchanged files are never read back from disk.
    private List<string> UnpackBuiltIn()
    {
        var foldersToLoad = new List<string>();
        try
        {
            string voices = Path.Combine(Paths.CachePath, "BoscaliSummer", "voices"), root = Path.Combine(voices, "built-in");

            if (Directory.Exists(voices))
                foreach (string old in Directory.GetDirectories(voices))
                    if (!string.Equals(old, root, StringComparison.OrdinalIgnoreCase))
                        try { Directory.Delete(old, true); }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            ModLog.WarnOnce("ChatterVoices.PruneCache:" + Path.GetFileName(old), ex);
                        }
            string stamp = Path.Combine(root, "build.txt"), indexFile = Path.Combine(root, "index.txt");
            string build = AssetStore.Stamp;
            bool sameBuild = File.Exists(stamp) && File.ReadAllText(stamp) == build;
            Dictionary<string, string> index = sameBuild ? null : ReadIndex(indexFile);
            var written = new List<string>();
            var folders = new SortedSet<string>(StringComparer.Ordinal);
            var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { stamp, indexFile };
            ArraySegment<string> names = AssetStore.WithPrefix(BuiltInPrefix);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names.Array[names.Offset + i];
                string[] parts = name.Substring(BuiltInPrefix.Length).Split('\\', '/');
                if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) continue;
                string folder = Path.Combine(root, parts[0]), file = Path.Combine(folder, parts[1]), key = parts[0] + "/" + parts[1];
                long streamLength = AssetStore.StreamBytes(name);
                if (streamLength <= 0 || streamLength > MaxFileBytes) continue;
                bool sized = File.Exists(file) && new FileInfo(file).Length == streamLength;
                if (!sized || !sameBuild)
                {
                    byte[] bytes = AssetStore.Bytes(name, (int)MaxFileBytes);
                    if (bytes == null) continue;
                    string print = bytes.Length + ":" + Fnv64(bytes).ToString("x16");
                    if (!sized || index == null || !index.TryGetValue(key, out string had) || had != print)
                    {
                        Directory.CreateDirectory(folder);
                        File.WriteAllBytes(file, bytes);
                    }
                    written.Add(key + "\t" + print);
                }
                shipped.Add(file);
                folders.Add(folder);
            }
            Directory.CreateDirectory(root);
            if (!sameBuild)
            {
                foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    if (!shipped.Contains(file)) File.Delete(file);
                File.WriteAllLines(indexFile, written);
                File.WriteAllText(stamp, build);
            }
            foldersToLoad.AddRange(folders);
        }
        catch (Exception e) { log?.LogWarning("[Chatter] could not unpack the built-in voices: " + e.Message); }
        return foldersToLoad;
    }

    private static Dictionary<string, string> ReadIndex(string file)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return index;
        foreach (string row in File.ReadAllLines(file))
        {
            int tab = row.IndexOf('\t');
            if (tab > 0) index[row.Substring(0, tab)] = row.Substring(tab + 1);
        }
        return index;
    }

    private static ulong Fnv64(byte[] bytes)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte b in bytes) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    public void Deactivate()
    {
        preparationCancellation?.Cancel();
        preparationCancellation?.Dispose();
        preparationCancellation = null;
        preparation = null;
        foreach (Load load in loads) { load.Request.Abort(); load.Request.Dispose(); }
        loads.Clear();
        queue.Clear();
        foreach (Pack pack in packs)
            if (!pack.FromBundle && pack.Clips != null)
                foreach (AudioClip clip in pack.Clips) if (clip != null) UnityEngine.Object.Destroy(clip);
        packs.Clear();
        assigned.Clear();
        decodedBytes = 0;
        active = false;
        selection = null;
    }

    private string Find(string name)
    {
        if (name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        foreach (string root in Roots())
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.EnumerateDirectories(root))
                if (string.Equals(Path.GetFileName(folder), name, StringComparison.OrdinalIgnoreCase) &&
                    (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0) return folder;
        }
        return null;
    }

    private static void ParsePackManifest(Pack pack, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (string raw in text.Split('\n'))
        {
            string row = raw.TrimEnd('\r');
            int colon = row.IndexOf(':');
            if (colon < 1) continue;
            string key = row.Substring(0, colon).Trim().ToLowerInvariant(), value = row.Substring(colon + 1).Trim().ToLowerInvariant();
            if (key == "net" && value.Length > 0) pack.Net = value;
            else if (key == "character" && value.Length > 0) pack.Character = value;
            else if (key == "persona")
                foreach (string p in value.Split(',')) if (p.Trim().Length > 0) pack.Personas.Add(p.Trim());
        }
    }

    private void IndexBundlePacks(List<Pack> prepared, string[] bundleAssets, Dictionary<string, string> manifests,
        ChatterLibrary chatter, CancellationToken cancellation)
    {
        var byPack = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string assetPath in bundleAssets)
        {
            if (string.IsNullOrEmpty(assetPath)) continue;
            string normalized = assetPath.Replace('\\', '/');
            int slash = normalized.LastIndexOf('/');
            if (slash <= 0) continue;
            int prevSlash = normalized.LastIndexOf('/', slash - 1);
            if (prevSlash < 0) continue;
            string packName = normalized.Substring(prevSlash + 1, slash - prevSlash - 1);
            if (packName.Length == 0) continue;
            if (!byPack.TryGetValue(packName, out List<string> list)) byPack[packName] = list = new List<string>();
            list.Add(assetPath);
        }

        var exact = new List<string>();
        var fallback = new List<string>();
        Func<string, bool> known = chatter.Events.ContainsKey;
        foreach (KeyValuePair<string, List<string>> entry in byPack)
        {
            if (cancellation.IsCancellationRequested) return;
            var pack = new Pack { Name = entry.Key, BuiltIn = true, FromBundle = true };
            if (manifests != null && manifests.TryGetValue(entry.Key, out string text))
                ParsePackManifest(pack, text);
            entry.Value.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string assetPath in entry.Value)
            {
                if (pack.Files.Count >= MaxClipsPerPack) break;
                exact.Clear();
                fallback.Clear();
                ChatterVoiceKeys.Of(Path.GetFileNameWithoutExtension(assetPath), pack.Net, known, exact, fallback);
                if (exact.Count == 0 && fallback.Count == 0) continue;
                int index = pack.Files.Count;
                pack.Files.Add(assetPath);
                foreach (string key in exact) Index(pack.Exact, key, index);
                foreach (string key in fallback) Index(pack.Fallback, key, index);
            }
            prepared.Add(pack);
            log?.LogInfo("[Chatter] bundled voice pack " + pack.Name + ": " + pack.Files.Count + " clips (" + pack.Net +
                (pack.Character != null ? ", character " + pack.Character : pack.Personas.Count > 0 ? ", " + string.Join("/", pack.Personas) : "") + ")");
        }
    }

    private void Index(List<Pack> prepared, string folder, string name, ChatterLibrary chatter, bool builtIn)
    {
        var pack = new Pack { Name = name, BuiltIn = builtIn };
        string manifest = Path.Combine(folder, "pack.txt");
        if (File.Exists(manifest) && new FileInfo(manifest).Length < 4096)
            ParsePackManifest(pack, File.ReadAllText(manifest));
        var exact = new List<string>();
        var fallback = new List<string>();
        Func<string, bool> known = chatter.Events.ContainsKey;
        int inspected = 0, cap = builtIn ? MaxClipsPerPack : 256;
        foreach (string file in Directory.EnumerateFiles(folder))
        {
            if (++inspected > 4096 || pack.Files.Count >= cap) break;
            var info = new FileInfo(file);
            if (!IsSupportedAudioFile(file) || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length <= 0 || info.Length > MaxFileBytes) continue;
            exact.Clear();
            fallback.Clear();
            ChatterVoiceKeys.Of(Path.GetFileNameWithoutExtension(file), pack.Net, known, exact, fallback);
            if (exact.Count == 0 && fallback.Count == 0) continue;
            int index = pack.Files.Count;
            pack.Files.Add(file);
            foreach (string key in exact) Index(pack.Exact, key, index);
            foreach (string key in fallback) Index(pack.Fallback, key, index);
        }
        prepared.Add(pack);
        log?.LogInfo("[Chatter] voice pack " + name + ": " + pack.Files.Count + " clips (" + pack.Net +
            (pack.Character != null ? ", character " + pack.Character : pack.Personas.Count > 0 ? ", " + string.Join("/", pack.Personas) : "") + ")");
    }

    private static void Index(Dictionary<string, List<int>> map, string key, int file)
    {
        if (!map.TryGetValue(key, out List<int> list)) map[key] = list = new List<int>();
        list.Add(file);
    }

    private static bool IsSupportedAudioFile(string file) =>
        file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);

    public void Tick()
    {
        if (preparation != null)
        {
            if (!preparation.IsCompleted) return;
            if (preparation.Status == TaskStatus.RanToCompletion)
                foreach (Pack pack in preparation.Result)
                {
                    pack.Clips = new AudioClip[pack.Files.Count];
                    pack.State = new byte[pack.Files.Count];
                    packs.Add(pack);
                }
            else log?.LogWarning("[Chatter] could not prepare the voice packs: " + preparation.Exception?.GetBaseException().Message);
            preparation = null;
            preparationCancellation.Dispose();
            preparationCancellation = null;
            Prewarm();
        }
        for (int i = loads.Count - 1; i >= 0; i--)
            if (loads[i].Request.isDone) { Finish(loads[i]); loads.RemoveAt(i); }
        // Even a failed Start consumes a slot this frame. A bad pack cannot
        // synchronously drain the entire queue during one Update.
        int attempts = MaxInFlight;
        while (loads.Count < MaxInFlight && attempts > 0 && queue.Count > 0 && decodedBytes < MaxDecodedBytes)
        {
            attempts--;
            (Pack Pack, int File) next = queue.Dequeue();
            if (next.Pack.FromBundle)
            {
                LoadFromBundle(next);
            }
            else
            {
                Start(next);
            }
        }
        if (!warmed && active && !Loading) warmed = true;
    }

    // shortcut: "frequent" is approximated by priority (Emergency/Tactical first); upgrade with real air counts if the warm set misses.
    private void Prewarm()
    {
        foreach (Pack pack in packs)
            foreach (KeyValuePair<string, List<int>> entry in pack.Exact)
                if (entry.Key.StartsWith("word:", StringComparison.Ordinal))
                    foreach (int file in entry.Value) Request(pack, file);
        if (library == null) return;
        var events = new List<ChatterEventDef>(library.Events.Values);
        events.Sort((a, b) => b.Priority != a.Priority ? b.Priority.CompareTo(a.Priority) : string.CompareOrdinal(a.Id, b.Id));
        for (int i = 0; i < events.Count && i < PrewarmEvents; i++)
            foreach (Pack pack in packs) Want(pack, events[i]);
    }

    // Starts loading the clips a speaker may need for this event; called on Raise.
    public void Want(ChatterSpeaker speaker, string evt)
    {
        if (packs.Count == 0 || speaker == null || library == null || !library.Events.TryGetValue(evt, out ChatterEventDef def)) return;
        Pack pack = PackFor(speaker.Id, speaker.Net, speaker.Character, speaker.Persona);
        if (pack != null) Want(pack, def);
    }

    private void Want(Pack pack, ChatterEventDef def)
    {
        foreach (ChatterLineDef line in def.Lines)
        {
            Request(pack, pack.Exact, ChatterVoiceKeys.Line(line.Id));
            if (line.Segments != null)
                foreach (ChatterSegment segment in line.Segments)
                    if (segment.Key != null) Request(pack, pack.Exact, ChatterVoiceKeys.Line(segment.Key));
        }
        Request(pack, pack.Exact, def.Id);
        Request(pack, pack.Fallback, def.Id);
    }

    private void Request(Pack pack, Dictionary<string, List<int>> map, string key)
    {
        if (map.TryGetValue(key, out List<int> files)) foreach (int file in files) Request(pack, file);
    }

    private void Request(Pack pack, int file)
    {
        if (pack.State[file] != Idle) return;
        pack.State[file] = Queued;
        queue.Enqueue((pack, file));
    }

    private void LoadFromBundle((Pack Pack, int File) next)
    {
        next.Pack.State[next.File] = Failed;
        try
        {
            AudioClip clip = voicesBundle != null ? voicesBundle.LoadAsset<AudioClip>(next.Pack.Files[next.File]) : null;
            long bytes = clip == null ? 0 : System.Math.Max(1024L, (long)(clip.length * 4096f));
            if (clip != null && clip.loadState == AudioDataLoadState.Loaded && clip.length > 0f && clip.length <= MaxClipSeconds &&
                decodedBytes + bytes <= MaxDecodedBytes)
            {
                next.Pack.Clips[next.File] = clip;
                next.Pack.State[next.File] = Loaded;
                decodedBytes += bytes;
            }
        }
        catch (Exception e)
        {
            log?.LogWarning("[Chatter] bundled clip load failed: " + e.Message);
        }
    }

    private void Start((Pack Pack, int File) next)
    {
        UnityWebRequest request = null;
        try
        {
            string file = next.Pack.Files[next.File];
            request = UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri, BoscaliSummer.Core.Effects.Fx.AudioKit.InferAudioType(file));
            if (next.Pack.BuiltIn && request.downloadHandler is DownloadHandlerAudioClip handler) handler.compressed = true;
            request.timeout = 10;
            request.SendWebRequest();
            loads.Add(new Load(next.Pack, next.File, request));
        }
        catch (Exception e)
        {
            request?.Dispose();
            next.Pack.State[next.File] = Failed;
            log?.LogWarning("[Chatter] clip load failed: " + e.Message);
        }
    }

    private void Finish(Load load)
    {
        AudioClip clip = null;
        load.Pack.State[load.File] = Failed;
        try
        {
            if (load.Request.result == UnityWebRequest.Result.Success) clip = DownloadHandlerAudioClip.GetContent(load.Request);

            long bytes = clip == null ? 0 : load.Pack.BuiltIn ? new FileInfo(load.Pack.Files[load.File]).Length
                : (long)clip.samples * clip.channels * sizeof(float);
            if (clip != null && clip.loadState == AudioDataLoadState.Loaded && clip.length > 0f && clip.length <= MaxClipSeconds &&
                bytes > 0 && decodedBytes + bytes <= MaxDecodedBytes)
            {
                load.Pack.Clips[load.File] = clip;
                load.Pack.State[load.File] = Loaded;
                decodedBytes += bytes;
                clip = null;
            }
        }
        catch (Exception e) { log?.LogWarning("[Chatter] clip decode failed: " + e.Message); }
        finally
        {
            if (clip != null) UnityEngine.Object.Destroy(clip);
            load.Request.Dispose();
        }
    }

    // Fills clips with what the line speaks, in order. False while a clip it needs is still loading (the caller waits
    // up to ChatterService.ClipWaitSeconds, then airs what it has). Segments are fragment keys "<hash>" (required) and
    // ChatterSpeech.WordPrefix + "<w1> <w2>" tokens, skipped whole when the voice lacks any of the words.
    public bool Resolve(in ChatterAired line, List<AudioClip> clips)
    {
        clips.Clear();
        if (line.Scripted || packs.Count == 0 || string.IsNullOrEmpty(line.SpeakerId)) return true;
        Pack pack = PackFor(line.SpeakerId, line.Net, line.Character, line.Persona);
        if (pack == null) return true;
        bool waiting = false, spoken = false, whole = true;
        if (line.Segments != null)
            foreach (string key in line.Segments)
            {
                spoken = true;
                if (key.StartsWith(ChatterSpeech.WordPrefix, StringComparison.Ordinal))
                {
                    Words(pack, key.Substring(ChatterSpeech.WordPrefix.Length), clips, ref waiting);
                    continue;
                }
                AudioClip fragment = Take(pack, pack.Exact, ChatterVoiceKeys.Line(key), ref waiting);
                if (fragment == null) { whole = false; break; }
                clips.Add(fragment);
            }
        if (!spoken || !whole)
        {
            clips.Clear();
            AudioClip clip = Take(pack, pack.Exact, ChatterVoiceKeys.Line(line.LineId ?? ""), ref waiting);
            if (clip == null) clip = Take(pack, pack.Exact, line.Event, ref waiting);
            if (clip == null) clip = Take(pack, pack.Fallback, line.Event, ref waiting);
            if (clip != null) clips.Add(clip);
        }
        return !waiting;
    }

    private void Words(Pack pack, string words, List<AudioClip> clips, ref bool waiting)
    {
        int start = clips.Count;
        foreach (string w in words.Split(' '))
        {
            if (w.Length == 0) continue;
            AudioClip word = Take(pack, pack.Exact, ChatterVoiceKeys.Word(w), ref waiting);
            if (word == null) { clips.RemoveRange(start, clips.Count - start); return; }
            clips.Add(word);
        }
    }

    public static float Pan(string speakerId) => ((Deterministic.HashString(speakerId ?? "") & 0xFF) / 255f - 0.5f) * 0.2f;

    private Pack PackFor(string speakerId, ChatterNet speakerNet, string character, string persona)
    {
        if (string.IsNullOrEmpty(speakerId)) return null;
        var identity = (speakerId, speakerNet, character, persona);
        if (assigned.TryGetValue(identity, out Pack pack)) return pack;
        string net = speakerNet.ToString().ToLowerInvariant();
        scratch.Clear();
        if (!string.IsNullOrEmpty(character))
            foreach (Pack p in packs) if (p.Character == character) scratch.Add(p);
        // User packs (with this persona, then generic ones such as WSO Yappinator folders) beat the built-in persona packs.
        if (scratch.Count == 0 && !string.IsNullOrEmpty(persona))
            foreach (Pack p in packs) if (p.Net == net && p.Character == null && p.Personas.Contains(persona) && !p.BuiltIn) scratch.Add(p);
        if (scratch.Count == 0)
            foreach (Pack p in packs) if (p.Net == net && p.Character == null && p.Personas.Count == 0 && !p.BuiltIn) scratch.Add(p);
        if (scratch.Count == 0 && !string.IsNullOrEmpty(persona))
            foreach (Pack p in packs) if (p.Net == net && p.Character == null && p.Personas.Contains(persona)) scratch.Add(p);
        if (scratch.Count == 0)
            foreach (Pack p in packs) if (p.Net == net && p.Character == null && p.Personas.Count == 0) scratch.Add(p);
        pack = scratch.Count == 0 ? null : scratch[(int)(Deterministic.HashString(speakerId) % (uint)scratch.Count)];
        scratch.Clear();
        if (assigned.Count >= 256) assigned.Clear();
        assigned[identity] = pack;
        return pack;
    }

    // Rotates takes per key; queues unloaded takes and reports waiting when none of them is ready yet.
    private AudioClip Take(Pack pack, Dictionary<string, List<int>> map, string key, ref bool waiting)
    {
        if (string.IsNullOrEmpty(key) || !map.TryGetValue(key, out List<int> files)) return null;
        bool queued = false;
        pack.Turn.TryGetValue(key, out int turn);
        for (int i = 0; i < files.Count; i++)
        {
            int file = files[(turn + i) % files.Count];
            if (pack.State[file] == Loaded && pack.Clips[file] != null)
            {
                pack.Turn[key] = (turn + i + 1) % files.Count;
                return pack.Clips[file];
            }
            Request(pack, file);
            if (pack.State[file] == Queued && decodedBytes < MaxDecodedBytes) queued = true;
        }
        // Only wait if no usable take exists for this key. Preserve any
        // outstanding wait for a different segment of the same transmission.
        waiting |= queued;
        return null;
    }
}
