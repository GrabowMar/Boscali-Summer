using System;
using System.IO;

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

    // Text of a shipped asset, read by entry name from the packed containers in assets/ through the mod's own reader.
    public static string Asset(string name)
    {
        if (assets == null)
        {
            assets = new BoscaliSummer.Core.Assets.BsaIndex();
            assets.Mount(Path("assets"), problem => throw new InvalidDataException(problem));
        }
        byte[] data = assets.ReadBytes(name, int.MaxValue);
        if (data == null) throw new FileNotFoundException(name + " is in no container under " + Path("assets") + " (run `nomod asset pack`)");
        return new System.Text.UTF8Encoding(false).GetString(data).TrimStart('﻿');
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
