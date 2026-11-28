using System;
using UnityEngine.SceneManagement;

namespace BoscaliSummer.Core.Diagnostics
{
    public static class NOModKitTelemetry
    {
        public static string Snapshot() => FootprintProfiler.SnapshotJson();

        public static string Control(string key, string value)
        {
            try
            {
                switch ((key ?? "").Trim().ToLowerInvariant())
                {
                    case "profiling":
                        string wanted = (value ?? "").Trim().ToLowerInvariant();
                        if (wanted == "off" || wanted == "false" || wanted == "0")
                        {
                            FootprintProfiler.Stop();
                            return "{\"ok\":true,\"profiling\":false}";
                        }
                        string mode = FootprintProfiler.Start(wanted == "deep");
                        return "{\"ok\":true,\"profiling\":true,\"mode\":\"" + mode + "\"}";
                    case "watch":
                        FootprintProfiler.Watch = value ?? "";
                        return "{\"ok\":true,\"applies\":\"next profiling start\"}";
                    case "reset":
                        FootprintProfiler.ResetWindow();
                        return "{\"ok\":true}";
                    default:
                        return "{\"ok\":false,\"error\":\"unknown key; use profiling=on|deep|off, reset or watch\"}";
                }
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + ex.GetType().Name + "\"}";
            }
        }

        internal static void StartWhenReady(bool deep)
        {
            void OnLoaded(Scene scene, LoadSceneMode loadMode)
            {
                SceneManager.sceneLoaded -= OnLoaded;
                if (!FootprintProfiler.Running) FootprintProfiler.Start(deep);
            }
            SceneManager.sceneLoaded += OnLoaded;
        }
    }
}
