using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Loads the built-in scenario scripts and the player's own .scenario files, reloads them when a file changes, and keeps
/// the campaign progress file.
/// </summary>
internal sealed class ScenarioLibrary
{
    private const string ResourcePrefix = "BoscaliSummer.Scenario.", Extension = ".scenario", ProgressFile = "progress.txt";
    private const long MaxScriptBytes = 512 * 1024;
    private const int MaxUserScripts = 64;

    private readonly ManualLogSource log;
    private readonly List<ScenarioDef> scripts = new List<ScenarioDef>();
    private string stamp;
    private float nextScan;

    public string Folder { get; }
    public IReadOnlyList<ScenarioDef> Scripts => scripts;
    public ScenarioProgress Progress { get; }

    public int Revision { get; private set; }

    public ScenarioLibrary(string folder, ManualLogSource logger)
    {
        Folder = folder;
        log = logger;
        string saved = null;
        try
        {
            string path = Path.Combine(Folder, ProgressFile);
            if (File.Exists(path)) saved = File.ReadAllText(path);
        }
        catch (IOException error) { log?.LogWarning("[Scenario] campaign progress could not be read: " + error.Message); }
        catch (UnauthorizedAccessException error) { log?.LogWarning("[Scenario] campaign progress could not be read: " + error.Message); }
        Progress = ScenarioProgress.Parse(saved);
        stamp = Stamp();
        Load();
    }

    public ScenarioDef Find(string id)
    {
        if (id == null) return null;
        foreach (ScenarioDef script in scripts)
            if (script.Id == id) return script;
        return null;
    }

    public void Refresh()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 2f;
        string now = Stamp();
        if (now == stamp) return;
        stamp = now;
        Load();
    }

    public void SaveProgress()
    {
        try { Directory.CreateDirectory(Folder); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ModLog.WarnOnce("ScenarioLibrary.SaveProgressDir", ex);
        }
        if (!AtomicFile.WriteAllText(Path.Combine(Folder, ProgressFile), Progress.Format(), out string error))
            log?.LogWarning("[Scenario] campaign progress could not be saved: " + error);
    }

    private void Load()
    {
        scripts.Clear();
        ArraySegment<string> mounted = AssetStore.WithPrefix(ResourcePrefix);
        if (mounted.Array != null)
        {
            int end = mounted.Offset + mounted.Count;
            for (int i = mounted.Offset; i < end; i++)
            {
                string resource = mounted.Array[i];
                if (!resource.EndsWith(Extension, StringComparison.Ordinal)) continue;
                string text = AssetStore.Text(resource, (int)MaxScriptBytes);
                if (text != null) Add(resource.Substring(ResourcePrefix.Length), text, false);
            }
        }
        foreach (string file in UserFiles())
        {
            try
            {
                if (new FileInfo(file).Length > MaxScriptBytes) { log?.LogWarning("[Scenario] " + Path.GetFileName(file) + " is larger than 512 KB; skipped."); continue; }
                Add(Path.GetFileName(file), File.ReadAllText(file), true);
            }
            catch (IOException error) { log?.LogWarning("[Scenario] " + Path.GetFileName(file) + " could not be read: " + error.Message); }
            catch (UnauthorizedAccessException error) { log?.LogWarning("[Scenario] " + Path.GetFileName(file) + " could not be read: " + error.Message); }
        }
        Revision++;
        log?.LogInfo("[Scenario] " + scripts.Count + " mission script(s) loaded; your own go in " + Folder);
    }

    private void Add(string source, string text, bool fromUser)
    {
        ScenarioDef script = ScenarioParser.Parse(source, text);
        foreach (string error in script.Errors) log?.LogWarning("[Scenario] " + error);
        if (script.Id == null || string.IsNullOrEmpty(script.Title) || string.IsNullOrEmpty(script.Base)) return;
        int same = scripts.FindIndex(other => other.Id == script.Id);
        if (same >= 0)
        {
            if (!fromUser) { log?.LogWarning("[Scenario] " + source + " repeats the id '" + script.Id + "'; skipped."); return; }
            log?.LogInfo("[Scenario] " + source + " replaces the built-in script '" + script.Id + "'.");
            scripts.RemoveAt(same);
        }
        scripts.Add(script);
    }

    private string[] UserFiles()
    {
        try
        {
            if (!Directory.Exists(Folder)) return Array.Empty<string>();
            string[] files = Directory.GetFiles(Folder, "*" + Extension);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            if (files.Length > MaxUserScripts) Array.Resize(ref files, MaxUserScripts);
            return files;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ModLog.WarnOnce("ScenarioLibrary.UserFiles", ex);
            return Array.Empty<string>();
        }
    }

    private string Stamp()
    {
        var text = new System.Text.StringBuilder();
        foreach (string file in UserFiles())
        {
            try
            {
                var info = new FileInfo(file);
                text.Append(info.Name).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append(';');
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ModLog.WarnOnce("ScenarioLibrary.Stamp:" + Path.GetFileName(file), ex);
            }
        }
        return text.ToString();
    }
}
