using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;

namespace BoscaliSummer.Core.Storage;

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
    public static string UserContent(string name, ManualLogSource log)
    {
        string target = Path.Combine(Paths.ConfigPath, "BoscaliSummer", name);
        string legacy = Path.Combine(Paths.PluginPath, "BoscaliSummer", name);
        try
        {
            if (!Directory.Exists(target) && Directory.Exists(legacy))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                Directory.Move(legacy, target);
                log?.LogInfo("Moved " + name + " from the plugins folder to BepInEx/config/BoscaliSummer/" + name + ".");
            }
        }
        catch (Exception error)
        {
            log?.LogWarning("Could not move " + legacy + " to " + target + " (" + error.Message + "); move it by hand.");
        }
        return target;
    }
}
