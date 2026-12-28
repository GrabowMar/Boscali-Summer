using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BoscaliSummer.Tests;

internal static class TestRepo
{
    private static string cachedRoot;
    private static BoscaliSummer.Core.Assets.BsaIndex assets;

    public static string Root
    {
        get
        {
            if (cachedRoot != null) return cachedRoot;
            cachedRoot = ResolveRoot();
            return cachedRoot;
        }
    }

    public static string Path(params string[] relativeParts)
    {
        string combined = Root;
        for (int i = 0; i < relativeParts.Length; i++)
            combined = System.IO.Path.Combine(combined, relativeParts[i]);
        return combined;
    }

    /// <summary>Text of a shipped asset, by entry name.</summary>
    public static string Asset(string name)
    {
        byte[] data = Assets("wing.bsa").ReadBytes(name, int.MaxValue); // the only pack with text that tests read
        if (data == null) throw new FileNotFoundException(name + " is in no container under " + Path("assets") + " (run `nomod asset pack`)");
        return new UTF8Encoding(false).GetString(data).TrimStart('\ufeff');
    }

    /// <summary>The packed containers in assets/, through the mod's own reader. Skips the calling test when a pack it names is not downloaded.</summary>
    public static BoscaliSummer.Core.Assets.BsaIndex Assets(params string[] packs)
    {
        NeedAssetPacks(packs);
        if (assets != null) return assets;
        var index = new BoscaliSummer.Core.Assets.BsaIndex();
        var problems = new List<string>();
        index.Mount(Path("assets"), problems.Add);
        if (problems.Count > MissingPacks().Count) throw new InvalidDataException(string.Join("\n", problems));
        return assets = index;
    }

    /// <summary>Skips the calling test unless the packs it names, or all of them when it names none, are here and not Git LFS pointers.</summary>
    public static void NeedAssetPacks(params string[] names)
    {
        List<string> missing = MissingPacks();
        if (names.Length > 0) missing.RemoveAll(pack => Array.IndexOf(names, pack) < 0);
        if (missing.Count == 0) return;
        string which = names.Length == 0 ? $"{missing.Count} asset packs" : string.Join(" and ", missing);
        string include = names.Length == 0 ? "" : " --include=" + string.Join(",", missing.ConvertAll(pack => "assets/" + pack));
        throw new SkippedException($"{which} not downloaded; run: git lfs pull{include}");
    }

    private static List<string> MissingPacks()
    {
        const string PointerStart = "version https://git-lfs";
        var missing = new List<string>();
        var start = new byte[PointerStart.Length];
        foreach (string pack in Directory.GetFiles(Path("assets"), "*.bsa"))
        {
            using FileStream stream = File.OpenRead(pack);
            if (stream.Read(start, 0, start.Length) == start.Length && Encoding.ASCII.GetString(start) == PointerStart) missing.Add(System.IO.Path.GetFileName(pack));
        }
        missing.Sort(StringComparer.Ordinal);
        return missing;
    }

    private static string ResolveRoot()
    {
        string[] seeds = { AppContext.BaseDirectory, Environment.CurrentDirectory };
        for (int i = 0; i < seeds.Length; i++)
        {
            string found = WalkUp(seeds[i]);
            if (found != null) return found;
        }
        throw new DirectoryNotFoundException("Could not locate BoscaliSummer.csproj from BaseDirectory or CurrentDirectory.");
    }

    private static string WalkUp(string start)
    {
        if (string.IsNullOrEmpty(start)) return null;
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "BoscaliSummer.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
