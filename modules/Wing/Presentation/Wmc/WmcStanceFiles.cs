using System.Collections.Generic;
using System.IO;

using BoscaliSummer.Modules.Wing.Domain;
using BoscaliSummer.Modules.Wing.Domain.Pure;
using BoscaliSummer.Modules.Wing.Runtime;
using BoscaliSummer.Modules.Wing.Configuration;

namespace BoscaliSummer.Modules.Wing.Presentation
{
    internal static class WmcStanceFiles
    {
        private static StanceBook book;

        private static bool unreadable;

        private static string FilePath => Path.Combine(WingConfig.RecordsRoot, "stances.user.json");

        public static StanceBook Book
        {
            get
            {
                if (book != null) return book;
                var errors = new List<string>();
                string json = WmcUserFile.Read(FilePath, errors, out unreadable);
                book = StanceBook.FromJson(json, StanceDoctrine.BuiltIns, errors);
                WmcUserFile.Report("[Stances]", FilePath, errors, keepAside: !unreadable);
                return book;
            }
        }

        public static bool Save()
        {
            StanceBook b = Book;
            if (unreadable)
            {
                WingLog.Logger.LogWarning("[Stances] not saving: stances.user.json could not be read this session, so it is left as it is");
                return false;
            }
            return WmcUserFile.Write("[Stances]", FilePath, b.ToJson());
        }
    }
}
