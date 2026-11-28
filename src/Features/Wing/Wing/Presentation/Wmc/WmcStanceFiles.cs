using System.Collections.Generic;
using System.IO;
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
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;


namespace BoscaliSummer.Features.Wing.Presentation.Wmc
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
