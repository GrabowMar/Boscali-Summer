using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Features.Radio.Runtime;

internal sealed class RadioLibrary
{
    public const int MaximumChannels = 32;
    public const int MaximumTracks = 512;
    public const long MaximumTrackBytes = 512L * 1024L * 1024L;

    public RadioChannel[] Channels { get; }
    public int TrackCount { get; }

    private RadioLibrary(RadioChannel[] channels, int trackCount)
    {
        Channels = channels;
        TrackCount = trackCount;
    }

    public static void EnsureStarterLayout(string root, ManualLogSource logger)
    {
        Directory.CreateDirectory(root);

        string readmePath = Path.Combine(root, "README.txt");
        if (!File.Exists(readmePath))
        {
            const string resourceName = "BoscaliSummer.RadioAssets.stations-readme.txt";
            byte[] bytes = AssetStore.Bytes(resourceName);
            if (bytes == null)
                logger?.LogWarning("Embedded radio starter asset missing: " + resourceName);
            else
                File.WriteAllBytes(readmePath, bytes);
        }

        for (int i = 0; i < BuiltInStationRules.ImportFolderNames.Length; i++)
            Directory.CreateDirectory(Path.Combine(root, BuiltInStationRules.ImportFolderNames[i]));
    }

    public static RadioLibrary Scan(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("A radio library root is required.", nameof(root));

        string canonicalRoot = Path.GetFullPath(root);
        Directory.CreateDirectory(canonicalRoot);

        var channels = new List<RadioChannel>();
        int totalTracks = 0;

        AddChannel(channels, "LOCAL", canonicalRoot, canonicalRoot, ref totalTracks);

        var directories = new List<DirectoryInfo>();
        foreach (DirectoryInfo directory in new DirectoryInfo(canonicalRoot).EnumerateDirectories())
            if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
                directories.Add(directory);
        directories.Sort((left, right) =>
            StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));

        for (int i = 0; i < directories.Count && channels.Count < MaximumChannels; i++)
        {
            if (totalTracks >= MaximumTracks) break;
            AddChannel(
                channels, CleanLabel(directories[i].Name), directories[i].FullName,
                canonicalRoot, ref totalTracks);
        }

        return new RadioLibrary(channels.ToArray(), totalTracks);
    }

    public static bool IsSupportedExtension(string extension) =>
        string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase);

    private static void AddChannel(
        List<RadioChannel> channels,
        string name,
        string directory,
        string root,
        ref int totalTracks)
    {
        var paths = new List<string>();
        bool builtIn = BuiltInStationRules.IsBroadcastFolder(name);
        foreach (string candidate in StationFiles(directory, directory != root))
        {
            if (totalTracks + paths.Count >= MaximumTracks) break;
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(candidate);
                var info = new FileInfo(fullPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    info.Length <= 0 || info.Length > MaximumTrackBytes ||
                    !IsContained(root, fullPath) ||
                    !IsSupportedExtension(info.Extension))
                    continue;
                if (builtIn && Path.GetFileNameWithoutExtension(fullPath)
                        .EndsWith(" Bulletin", StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            paths.Add(fullPath);
        }

        paths.Sort(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0) return;

        var tracks = new RadioTrack[paths.Count];
        for (int i = 0; i < paths.Count; i++)
        {
            string extension = Path.GetExtension(paths[i]).ToLowerInvariant();
            tracks[i] = new RadioTrack(
                CleanLabel(Path.GetFileNameWithoutExtension(paths[i])), paths[i], extension);
        }
        channels.Add(new RadioChannel(name, tracks, directory == root));
        totalTracks += tracks.Length;
    }

    private static IEnumerable<string> StationFiles(string directory, bool nested)
    {
        var pending = new Queue<KeyValuePair<string, int>>();
        pending.Enqueue(new KeyValuePair<string, int>(directory, 0));
        while (pending.Count > 0)
        {
            KeyValuePair<string, int> next = pending.Dequeue();
            string[] files, dirs;
            try
            {
                files = Directory.GetFiles(next.Key);
                dirs = nested && next.Value < 4 ? Directory.GetDirectories(next.Key) : Array.Empty<string>();
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string file in files) yield return file;
            foreach (string sub in dirs)
                if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) == 0)
                    pending.Enqueue(new KeyValuePair<string, int>(sub, next.Value + 1));
        }
    }

    private static bool IsContained(string root, string path)
    {
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanLabel(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "UNTITLED";
        string clean = value.Replace('_', ' ').Trim();
        return clean.Length <= 48 ? clean : clean.Substring(0, 48);
    }
}

internal sealed class VanillaSoundtrackCatalog
{
    public const int MaximumClips = 128;
    public AudioClip[] All { get; private set; }

    public static bool TryCreate(out VanillaSoundtrackCatalog catalog)
    {
        catalog = null;
        MapSettings map;
        try
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            map = level != null ? level.LoadedMapSettings : null;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("RadioLibrary.LevelInfo", ex);
            return false;
        }
        if (map == null || FactionRegistry.factions.Count == 0) return false;

        var factions = new List<Faction>(FactionRegistry.factions);
        factions.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(
            left == null ? string.Empty : left.factionName,
            right == null ? string.Empty : right.factionName));

        var clips = new List<AudioClip>();
        var clipIds = new HashSet<int>();
        AddMapTracks(map, factions, clips, clipIds);

        try
        {
            MapSettingsManager manager = MapSettingsManager.i;
            MapSettingsManager.Map[] maps = manager != null ? manager.Maps : null;
            for (int i = 0; maps != null && i < maps.Length && clips.Count < MaximumClips; i++)
                AddMapTracks(maps[i] != null ? maps[i].Prefab : null, factions, clips, clipIds);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("RadioLibrary.OtherMapTracks", ex);
        }

        // Use music references only. The game's loaded audio also contains effects and speech.
        MusicManager music = SoundManager.i != null ? SoundManager.i.Music : null;
        if (music != null) AddUnique(clips, clipIds, music.menuMusic);
        var encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia != null && encyclopedia.aircraft != null)
            foreach (var aircraft in encyclopedia.aircraft)
                if (aircraft != null && aircraft.aircraftParameters != null)
                    AddUnique(clips, clipIds, aircraft.aircraftParameters.takeoffMusic);
        if (clips.Count == 0) return false;
        catalog = new VanillaSoundtrackCatalog { All = clips.ToArray() };
        return true;
    }

    private static void AddUnique(List<AudioClip> clips, HashSet<int> ids, AudioClip clip)
    {
        if (clips.Count < MaximumClips && clip != null && ids.Add(clip.GetInstanceID()))
            clips.Add(clip);
    }

    private static void AddMapTracks(
        MapSettings map,
        List<Faction> factions,
        List<AudioClip> clips,
        HashSet<int> clipIds)
    {
        if (map == null) return;
        for (int i = 0; i < factions.Count && clips.Count < MaximumClips; i++)
        {
            Faction faction = factions[i];
            if (faction == null) continue;
            try
            {
                AddUnique(clips, clipIds, map.GetStartMusic(faction));
                AddUnique(clips, clipIds, map.GetStrategicMusic(faction));
                AddUnique(clips, clipIds, map.GetTacticalMusic(faction));
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("RadioLibrary.FactionMusic:" + (faction.factionName ?? "?"), ex);
            }
        }
    }
}
