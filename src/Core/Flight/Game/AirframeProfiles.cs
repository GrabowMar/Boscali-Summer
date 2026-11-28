using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BoscaliSummer.Core.Flight.Control;

namespace BoscaliSummer.Core.Flight.Game
{
    internal static class AirframeProfiles
    {
        private static readonly Dictionary<string, AirframeProfile> cache = new Dictionary<string, AirframeProfile>();
        private static ProfileLibrary library;

        public static string DataRoot => Path.Combine(Paths.ConfigPath, "WingCommand", "v1");

        public static void Reload(ManualLogSource log)
        {
            string root = DataRoot;
            var profiles = new ProfileLibrary();
            Layer(profiles, "airframes.json", Embedded("WingCommand.airframes.json"), log);
            Layer(profiles, "airframes.calibrated.json", ReadIfExists(Path.Combine(root, "airframes.calibrated.json"), log), log);
            Layer(profiles, "airframes.user.json", ReadIfExists(Path.Combine(root, "airframes.user.json"), log), log);
            library = profiles;
            cache.Clear();
        }

        public static AirframeProfile For(Aircraft a, ManualLogSource log)
        {
            if (library == null) Reload(log);
            ProfileInputs inputs;
            try
            {
                inputs = ProfileReader.Read(a);
            }
            catch (System.Exception e)
            {
                log.LogWarning("[Profile] could not read the airframe's numbers, using the generic profile: " + e.Message);
                return AirframeProfile.Derive(new ProfileInputs { Class = SafeClassOf(a) });
            }
            string key = inputs.UnitName ?? "generic";
            if (cache.TryGetValue(key, out AirframeProfile p)) return p;
            try
            {
                inputs.LiftStallSpeed = ProfileReader.LiftStallSpeed(a);
            }
            catch (System.Exception e)
            {
                log.LogWarning("[Profile] could not read " + key + "'s wings: " + e.Message);
            }
            var rejected = new List<string>();
            p = library.Build(inputs, rejected);
            foreach (string r in rejected) log.LogWarning("[Data] airframe override ignored: " + r);
            cache[key] = p;
            log.LogDebug($"[Profile] {key}: stall {p.StallSpeed:0} m/s (published {inputs.PublishedStallKmh / 3.6f:0}, wings {inputs.LiftStallSpeed:0}), corner {p.CornerSpeed:0}, max {p.MaxSpeed:0}, " +
                $"g {p.GLimit:0.0}, roll {p.RollRateMaxDps:0} deg/s" +
                (p.Class != AirframeClass.FixedWing ? $", hover collective {p.HoverCollective:0.00}" : ""));
            return p;
        }

        private static AirframeClass SafeClassOf(Aircraft a)
        {
            try
            {
                return ProfileReader.ClassOf(a);
            }
            catch (System.Exception)
            {
                return AirframeClass.FixedWing;
            }
        }

        private static void Layer(ProfileLibrary profiles, string source, string json, ManualLogSource log)
        {
            if (json == null) return;
            foreach (string e in profiles.AddLayer(source, json)) log.LogWarning("[Data] " + e);
        }

        private static string Embedded(string name)
        {
            using (Stream s = typeof(Plugin).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return "";
                using (var reader = new StreamReader(s)) return reader.ReadToEnd();
            }
        }

        private static string ReadIfExists(string path, ManualLogSource log)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException e)
            {
                log.LogWarning($"[Data] could not read {path}: {e.Message}");
                return null;
            }
        }
    }
}
