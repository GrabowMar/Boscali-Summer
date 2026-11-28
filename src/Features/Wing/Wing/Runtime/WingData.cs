using System.Collections.Generic;
using System.IO;

using BoscaliSummer.Modules.Wing.Domain;
using BoscaliSummer.Modules.Wing.Configuration;
using BoscaliSummer.Core.Flight;
namespace BoscaliSummer.Modules.Wing.Runtime
{
    internal static class WingData
    {
        public static List<FormationDefinition> Formations { get; private set; } = new List<FormationDefinition>();
        public static ProfileLibrary Profiles { get; private set; } = new ProfileLibrary();

        public static void Load()
        {
            string root = WingConfig.DataRoot;
            Write(Path.Combine(root, "tuning.defaults.json"), Tuning.Export(Tuning.Types));
            string tuning = ReadIfExists(Path.Combine(root, "tuning.user.json"));
            if (tuning != null)
                foreach (string key in Tuning.Apply(tuning, Tuning.Types)) WingLog.Logger.LogWarning("[Data] tuning.user.json: ignored " + key);

            var errors = new List<string>();
            List<FormationDefinition> builtIns = FormationCatalog.Parse(Embedded("WingCommand.formations.json"), errors);
            foreach (string e in errors) WingLog.Logger.LogError("[Data] built-in formations: " + e);
            errors.Clear();
            string user = ReadIfExists(Path.Combine(root, "formations.user.json"));
            List<FormationDefinition> custom = user == null ? new List<FormationDefinition>() : FormationCatalog.Parse(user, errors);
            foreach (string e in errors) WingLog.Logger.LogWarning("[Data] formations.user.json: " + e);
            Formations = FormationCatalog.Merge(builtIns, custom);

            LoadProfiles();
            WingLog.Logger.LogInfo($"[Data] {Formations.Count} formations ({custom.Count} user); tuning and airframes from {root}");
        }

        public static void LoadProfiles()
        {
            string root = WingConfig.DataRoot;
            var profiles = new ProfileLibrary();
            Layer(profiles, "airframes.json", Embedded("WingCommand.airframes.json"));
            Layer(profiles, "airframes.calibrated.json", ReadIfExists(Path.Combine(root, "airframes.calibrated.json")));
            Layer(profiles, "airframes.user.json", ReadIfExists(Path.Combine(root, "airframes.user.json")));
            Profiles = profiles;
        }

        private static void Layer(ProfileLibrary profiles, string source, string json)
        {
            if (json == null) return;
            foreach (string e in profiles.AddLayer(source, json)) WingLog.Logger.LogWarning("[Data] " + e);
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

        private static void Write(string path, string text)
        {
            try
            {
                File.WriteAllText(path, text);
            }
            catch (IOException e)
            {
                WingLog.Logger.LogWarning($"[Data] could not write {path}: {e.Message}");
            }
        }
    }
}
