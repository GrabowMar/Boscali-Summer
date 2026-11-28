using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class WingLogExport
    {
        private const string FileName = "WingCommand-logs.txt";
        private static WingLogBuffer buffer;
        private static string status = "Exports mod log events only; message bodies are omitted for privacy.";

        internal static void Start()
        {
            buffer = new WingLogBuffer(WingLog.Logger, typeof(Plugin).Assembly);
            WingLog.Logger.LogEvent += OnLog;
        }

        internal static void Stop()
        {
            WingLog.Logger.LogEvent -= OnLog;
            buffer = null;
        }

        private static void OnLog(object sender, LogEventArgs e) =>
            buffer?.Record(e.Source, (int)e.Level, e.Data);

        internal static void DrawButton(ConfigEntryBase entry)
        {
            GUILayout.BeginVertical();
            if (GUILayout.Button("Export Wing Command logs"))
            {
                try
                {
                    var lines = buffer?.Snapshot();
                    if (lines == null) status = "Log capture is unavailable. Restart the game and retry.";
                    else
                    {
                        string directory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
                        var output = new List<string> { "Wing Command " + WingLog.FullVersion };
                        output.Add("Build=" + typeof(Plugin).Assembly.ManifestModule.ModuleVersionId);
                        var settings = WingSettings.Instance;

                        output.Add($"AI: configuredMode={settings.Mode.Value}, activeMode={WingFidelity.Mode}");
                        output.Add($"Debug: verbose={settings.VerboseLogging.Value}, devTools={settings.DevTools.Value}");
                        output.AddRange(lines);
                        File.WriteAllLines(Path.Combine(directory, FileName), output);
                        status = "Saved " + FileName + " beside dll (replaces previous export).";
                    }
                }
                catch (Exception)
                {
                    status = "Export failed. Check the plugin folder is writable and retry.";
                }
            }
            GUILayout.Label(status, new GUIStyle(GUI.skin.label) { wordWrap = true });
            GUILayout.EndVertical();
        }
    }
}
