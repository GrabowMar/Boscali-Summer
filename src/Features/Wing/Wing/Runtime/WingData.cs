using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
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
    internal static class WingData
    {
        public static List<FormationDefinition> Formations { get; private set; } = new List<FormationDefinition>();

        public static void Load()
        {
            string root = WingConfig.DataRoot;
            var errors = new List<string>();
            List<FormationDefinition> builtIns = FormationCatalog.Parse(Embedded("WingCommand.formations.json"), errors);
            foreach (string e in errors) WingLog.Logger.LogError("[Data] built-in formations: " + e);
            errors.Clear();
            string user = ReadIfExists(Path.Combine(root, "formations.user.json"));
            List<FormationDefinition> custom = user == null ? new List<FormationDefinition>() : FormationCatalog.Parse(user, errors);
            foreach (string e in errors) WingLog.Logger.LogWarning("[Data] formations.user.json: " + e);
            Formations = FormationCatalog.Merge(builtIns, custom);

            AirframeProfiles.Reload(WingLog.Logger);
            WingLog.Logger.LogInfo($"[Data] {Formations.Count} formations ({custom.Count} user); airframes from {root}");
        }

        private static string Embedded(string name)
        {
            using (Stream s = typeof(Plugin).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return "";
                using (var reader = new StreamReader(s)) return reader.ReadToEnd();
            }
        }

        private static string ReadIfExists(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException e)
            {
                WingLog.Logger.LogWarning($"[Data] could not read {path}: {e.Message}");
                return null;
            }
        }
    }
}
