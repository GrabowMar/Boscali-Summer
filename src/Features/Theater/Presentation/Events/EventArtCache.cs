using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Features.Theater;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

internal static class EventArtCache
{
    internal const int MaximumFileBytes = 2 * 1024 * 1024;
    internal const int MaximumDimension = 1024;

    private const int MaximumEntries = 64;

    private sealed class Entry
    {
        public Texture2D Texture;
        public Sprite Sprite;
        public bool Owned;
    }

    private static readonly Dictionary<string, Entry> Entries =
        new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    private static string root;
    private static bool prepared;
    private static EventsSettings settings;

    internal static bool PicturesEnabled => settings?.PicturesEnabled.Value != false;
    internal static void Configure(EventsSettings config) => settings = config;

    public static Sprite Get(string artKey, string fallbackKey)
    {
        if (!PicturesEnabled) return null;
        Sprite sprite = Load(artKey);
        if (sprite != null) return sprite;
        sprite = Load(fallbackKey);
        return sprite != null ? sprite : Load("default");
    }

    public static void Clear()
    {
        foreach (Entry entry in Entries.Values)
        {
            if (entry == null || !entry.Owned) continue;
            if (entry.Sprite != null) UnityEngine.Object.Destroy(entry.Sprite);
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
        }
        Entries.Clear();
    }

    private static Sprite Load(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (Entries.TryGetValue(key, out Entry cached)) return cached?.Sprite;
        if (Entries.Count >= MaximumEntries) return null;

        Entry entry = Read(key);
        Entries[key] = entry;
        return entry?.Sprite;
    }

    private static Entry Read(string key)
    {
        try
        {
            try
            {
                PrepareFolder();
                if (!string.IsNullOrEmpty(root))
                {
                    string path = Path.Combine(root, key + ".png");
                    if (!File.Exists(path)) path = Path.Combine(root, key + ".jpg");
                    if (File.Exists(path))
                    {
                        var info = new FileInfo(path);
                        if (info.Length > 0 && info.Length <= MaximumFileBytes)
                        {
                            Entry loose = Decode(File.ReadAllBytes(path));
                            if (loose != null) return loose;
                        }
                    }
                }
            }
            catch (Exception ex) { ModLog.WarnOnce("Events.ArtLoose", ex); }

            Sprite embedded = AssetStore.Sprite("BoscaliSummer.EventsArt." + key + ".jpg", 100f, MaximumFileBytes);
            return embedded != null ? new Entry { Sprite = embedded, Owned = false } : null;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Events.ArtRead", ex);
            return null;
        }
    }

    private static Entry Decode(byte[] data)
    {
        try
        {
            return AssetStore.TryDecodeSprite(data, MaximumDimension, "BoscaliEvents.Art",
                out Texture2D texture, out Sprite sprite) ? new Entry { Texture = texture, Sprite = sprite, Owned = true } : null;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Events.ArtDecode", ex);
            return null;
        }
    }

    private static void PrepareFolder()
    {
        if (prepared) return;
        prepared = true;
        root = ModFolders.UserContent("Events", Plugin.Logger);
        if (string.IsNullOrEmpty(root)) return;
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Events.ArtFolder", ex);
        }
    }
}
