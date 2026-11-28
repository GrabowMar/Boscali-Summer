using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Radio.Runtime
{
    internal sealed class RadioStationTrack
    {
        public string Title { get; }
        public string LocalPath { get; }
        public string Extension { get; }
        public AudioClip VanillaClip { get; }
        public bool IsLocal => !string.IsNullOrEmpty(LocalPath);

        private RadioStationTrack(
            string title, string localPath, string extension, AudioClip vanillaClip)
        {
            Title = title;
            LocalPath = localPath;
            Extension = extension;
            VanillaClip = vanillaClip;
        }

        public static RadioStationTrack Local(RadioTrack track) =>
            new RadioStationTrack(track.Title, track.Path, track.Extension, null);

        public static RadioStationTrack Vanilla(AudioClip clip) =>
            new RadioStationTrack(
                clip == null || string.IsNullOrWhiteSpace(clip.name)
                    ? "Original soundtrack"
                    : clip.name,
                null, null, clip);
    }

    internal sealed class RadioStation
    {
        public string Id { get; }
        public string Code { get; }
        public string Name { get; }
        public string IconPath { get; }
        public RadioDial Dial { get; }
        public RadioStationTrack[] Tracks { get; }

        public RadioStation(
            string id, string code, string name, string iconPath, RadioDial dial,
            RadioStationTrack[] tracks)
        {
            Id = id;
            Code = code;
            Name = name;
            IconPath = iconPath;
            Dial = dial;
            Tracks = tracks;
        }
    }

    internal sealed class VanillaSoundtrackCatalog
    {
        public const int MaximumClips = 30;
        private const int MaximumMapSources = 16;

        public AudioClip AgrapolSeed { get; private set; }
        public AudioClip MarisSeed { get; private set; }
        public AudioClip[] All { get; private set; }

        public static bool TryCreate(out VanillaSoundtrackCatalog catalog)
        {
            catalog = null;
            MapSettings map;
            try
            {
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                map = level == null ? null : level.LoadedMapSettings;
            }
            catch
            {
                return false;
            }
            if (map == null || FactionRegistry.factions.Count == 0) return false;

            var factions = new List<Faction>(FactionRegistry.factions);
            factions.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(
                left == null ? string.Empty : left.factionName,
                right == null ? string.Empty : right.factionName));

            var clips = new List<AudioClip>();
            var clipIds = new HashSet<int>();
            AudioClip agrapol = null;
            AudioClip maris = null;

            AddMapTracks(map, factions, clips, clipIds, ref agrapol, ref maris, true);

            try
            {
                MapSettingsManager manager = MapSettingsManager.i;
                MapSettingsManager.Map[] maps = manager == null ? null : manager.Maps;
                for (int i = 0; maps != null && i < maps.Length && i < MaximumMapSources &&
                    clips.Count < MaximumClips; i++)
                    AddMapTracks(maps[i]?.Prefab, factions, clips, clipIds,
                        ref agrapol, ref maris, false);
            }
            catch { }

            if (clips.Count == 0) return false;
            if (agrapol == null) agrapol = clips[0];
            if (maris == null) maris = clips.Count > 1 ? clips[1] : clips[0];
            catalog = new VanillaSoundtrackCatalog
            {
                AgrapolSeed = agrapol,
                MarisSeed = maris,
                All = clips.ToArray()
            };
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
            HashSet<int> clipIds,
            ref AudioClip agrapol,
            ref AudioClip maris,
            bool selectStationSeeds)
        {
            if (map == null) return;
            for (int i = 0; i < factions.Count && clips.Count < MaximumClips; i++)
            {
                Faction faction = factions[i];
                if (faction == null) continue;
                try
                {
                    AudioClip start = map.GetStartMusic(faction);
                    AudioClip strategic = map.GetStrategicMusic(faction);
                    AudioClip tactical = map.GetTacticalMusic(faction);
                    AddUnique(clips, clipIds, start);
                    AddUnique(clips, clipIds, strategic);
                    AddUnique(clips, clipIds, tactical);

                    if (!selectStationSeeds) continue;
                    AudioClip seed = strategic != null ? strategic : tactical != null ? tactical : start;
                    string name = faction.factionName ?? string.Empty;
                    if (agrapol == null && name.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0)
                        agrapol = seed;
                    if (maris == null && name.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0)
                        maris = seed;
                }
                catch { }
            }
        }
    }
}
