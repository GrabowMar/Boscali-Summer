using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Core.Ui;
using Newtonsoft.Json;

namespace BoscaliSummer.Core.Avionics;

/// <summary>
/// The language files: lang/&lt;code&gt;.json inside the DLL, and over it, line by line, the player's own file of the same name in
/// BepInEx/config/BoscaliSummer/lang.
/// </summary>
internal static class AvionicsLanguage
{
    private sealed class LanguageFile
    {
        [JsonProperty("name")] public string Name = null;
        [JsonProperty("fields")] public Dictionary<string, string> Fields = null;
        [JsonProperty("texts")] public Dictionary<string, string> Texts = null;
    }

    private const string Template = "template";

    private static readonly (string Code, string Name)[] Shipped =
    {
        (MfdStrings.English, "English"), ("de", "Deutsch"), ("fr", "Français"), ("pl", "Polski"), ("pt-BR", "Português (Brasil)"),
        ("ru", "Русский"), ("zh-CN", "简体中文"),
    };

    internal static string Folder => ModFolders.UserContent("lang");

    /// <summary>What the player can choose: the shipped languages, then their own files.</summary>
    internal static List<(string Code, string Name)> Available()
    {
        var all = new List<(string Code, string Name)>(Shipped);
        if (!Directory.Exists(Folder)) return all;
        foreach (string path in Directory.GetFiles(Folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string code = Path.GetFileNameWithoutExtension(path);
            if (code == Template || all.Exists(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))) continue;
            all.Add((code, OwnFile(code)?.Name ?? code));
        }
        return all;
    }

    internal static void Load(string code)
    {
        LanguageFile shipped = code == MfdStrings.English ? null : Parse(code, Embedded(code)), own = OwnFile(code);
        int used = MfdStrings.Apply(code, Merge(shipped?.Fields, own?.Fields), Merge(shipped?.Texts, own?.Texts),
            problem => Plugin.Logger.LogWarning("[lang] " + code + ": " + problem));
        AvStyleHost.WordingResolver = MfdStrings.Language == MfdStrings.English ? null : MfdStrings.Show;
        AvStyleHost.WordingSourceResolver = MfdStrings.Language == MfdStrings.English ? null : MfdStrings.Source;
        if (used > 0) Plugin.Logger.LogInfo("[lang] " + code + ": " + used + " wordings.");
        else if (code != MfdStrings.English) Plugin.Logger.LogWarning("[lang] no language file for \"" + code + "\", staying with English.");
    }

    /// <summary>Writes every English wording to template.json for a translator. Returns the file, or null and the reason.</summary>
    internal static string WriteTemplate(out string error)
    {
        string path = Path.Combine(Folder, Template + ".json");
        return AtomicFile.WriteAllText(path, Embedded(MfdStrings.English), out error) ? path : null;
    }

    private static LanguageFile OwnFile(string code)
    {
        string path = Path.Combine(Folder, code + ".json");
        try { return File.Exists(path) ? Parse(path, File.ReadAllText(path)) : null; }
        catch (IOException ex) { Plugin.Logger.LogWarning("[lang] cannot read " + path + ": " + ex.Message); return null; }
    }

    private static LanguageFile Parse(string name, string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonConvert.DeserializeObject<LanguageFile>(json); }
        catch (JsonException ex) { Plugin.Logger.LogWarning("[lang] " + name + " is not valid JSON: " + ex.Message); return null; }
    }

    internal static string DecodeEmbedded(Stream deflated, Stream plain)
    {
        if (deflated != null)
        {
            using var inflate = new DeflateStream(deflated, CompressionMode.Decompress, leaveOpen: true);
            using var reader = new StreamReader(inflate, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        if (plain == null) return null;
        using var plainReader = new StreamReader(plain, Encoding.UTF8);
        return plainReader.ReadToEnd();
    }

    private static string Embedded(string code)
    {
        System.Reflection.Assembly asm = typeof(AvionicsLanguage).Assembly;
        using Stream deflated = asm.GetManifestResourceStream("BoscaliSummer.lang." + code + ".json.deflate");
        if (deflated != null) return DecodeEmbedded(deflated, null);
        using Stream plain = asm.GetManifestResourceStream("BoscaliSummer.lang." + code + ".json");
        return DecodeEmbedded(null, plain);
    }

    private static Dictionary<string, string> Merge(Dictionary<string, string> shipped, Dictionary<string, string> own)
    {
        if (shipped == null || own == null) return shipped ?? own;
        foreach (KeyValuePair<string, string> line in own) shipped[line.Key] = line.Value;
        return shipped;
    }
}
