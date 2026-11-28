using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcUserFile
    {
        public static string Read(string path, List<string> errors, out bool unreadable)
        {
            unreadable = false;
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception e)
            {
                errors.Add(e.Message);
                unreadable = true;
                return null;
            }
        }

        public static void Report(string tag, string path, List<string> errors, bool keepAside)
        {
            string name = Path.GetFileName(path);
            foreach (string e in errors) WingLog.Logger.LogWarning(tag + " " + name + ": " + e);
            if (!keepAside || errors.Count == 0 || !File.Exists(path)) return;
            try
            {
                File.Copy(path, path + ".bad", true);
                WingLog.Logger.LogWarning(tag + " kept the unreadable " + name + " as " + name + ".bad");
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning(tag + " could not keep the unreadable " + name + " aside: " + e.Message);
            }
        }

        public static bool Write(string tag, string path, string json)
        {
            if (AtomicFile.WriteAllText(path, json, out string error)) return true;
            WingLog.Logger.LogWarning(tag + " could not save " + Path.GetFileName(path) + ": " + error);
            return false;
        }
    }
}
