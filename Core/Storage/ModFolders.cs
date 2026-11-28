using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;

namespace BoscaliSummer.Core.Storage
{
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
}
