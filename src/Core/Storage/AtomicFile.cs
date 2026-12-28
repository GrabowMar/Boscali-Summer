using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;

namespace BoscaliSummer.Core.Storage;

/// <summary>
/// Saves a text file through a temporary copy, so a crash or full disk while writing never leaves a half-written pilot,
/// preset or progress file.
/// </summary>
internal static class AtomicFile
{
    public static bool WriteAllText(string path, string text, out string error)
    {
        error = null;
        string tmp = path + ".tmp";
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, text ?? "");
            if (!File.Exists(path)) File.Move(tmp, path);
            else File.Replace(tmp, path, null);
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            try
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch (Exception cleanupError)
            {
                ModLog.WarnOnce("AtomicFile.CleanupTemp", cleanupError);
            }
            return false;
        }
    }
}

internal static class ModFolders
{
    public static string UserContent(string name, ManualLogSource log = null) =>
        Path.Combine(Paths.ConfigPath, "BoscaliSummer", name);
}
