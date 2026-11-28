using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ITacticalLog
    {
        void Radio(string text);

        IReadOnlyList<TacticalLogEntry> Entries { get; }

        int Revision { get; }
    }

    internal sealed class TacticalLogEntry
    {
        public const string Air = "AIR", Ground = "GROUND", RadioTraffic = "RADIO", News = "NEWS";

        public static readonly string[] Categories = { Air, Ground, RadioTraffic, News };

        public readonly string Stamp, Category, Text;
        public readonly bool HasPlace;
        public readonly float X, Z;

        public TacticalLogEntry(string stamp, string category, string text, bool hasPlace, float x, float z)
        {
            Stamp = stamp ?? "";
            Category = category ?? News;
            Text = text ?? "";
            HasPlace = hasPlace;
            X = x;
            Z = z;
        }
    }
}
