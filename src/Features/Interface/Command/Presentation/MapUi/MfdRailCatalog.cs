using System.Text;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal readonly struct MfdRailEntry
    {
        public MfdRailEntry(string code, string name, AvIcon glyph, MfdRailGroup group, int place)
        {
            Code = code;
            Name = name;
            Glyph = glyph;
            Group = group;
            Rank = (int)group * 100 + place;
        }

        public readonly string Code;
        public readonly string Name;
        public readonly AvIcon Glyph;
        public readonly MfdRailGroup Group;

        public readonly int Rank;

        public bool HasName => !string.IsNullOrEmpty(Name);
    }

    internal readonly struct MfdRailPlan
    {
        public const float KeyMax = 60f;
        public const float KeyMin = 44f;
        public const float Gap = 2f;
        public const float Pad = 4f;
        public const float GroupHeight = 16f;

        public readonly bool Fits;
        public readonly bool Groups;
        public readonly float KeyHeight;

        private MfdRailPlan(bool fits, bool groups, float keyHeight)
        {
            Fits = fits;
            Groups = groups;
            KeyHeight = (float)System.Math.Floor(System.Math.Min(KeyMax, keyHeight));
        }

        public static MfdRailPlan Resolve(float height, int keys, int groups)
        {
            if (keys <= 0) return new MfdRailPlan(true, false, KeyMax);

            float body = height - Pad * 2f - (keys - 1) * Gap;
            float dressed = (body - groups * GroupHeight) / keys;

            if (dressed >= 46f) return new MfdRailPlan(true, true, dressed);
            return new MfdRailPlan(body / keys >= KeyMin, false, body / keys);
        }
    }

    internal static class MfdRailCatalog
    {
        private const int MaxCodeLength = 8;

        private const AvIcon NeutralGlyph = AvIcon.ListDetails;

        public static MfdRailEntry For(string label)
        {
            string code = Sanitise(label, MaxCodeLength);
            MfdPage page = MfdPages.Find(code);
            if (page != null && page.Rail.Name != null)
                return new MfdRailEntry(code, page.Rail.Name, page.Rail.Glyph, page.Rail.Group, page.Rail.Place);

            switch (code)
            {
                case "WMC": return new MfdRailEntry(code, "WING", AvIcon.Formation, MfdRailGroup.Sortie, 0);
                case "PILOT": return new MfdRailEntry(code, "PILOT", AvIcon.Pilot, MfdRailGroup.Sortie, 1);
                case "SQD": return new MfdRailEntry(code, "PILOT", AvIcon.Pilot, MfdRailGroup.Sortie, 2);
                case "STR": return new MfdRailEntry(code, "THEATER", AvIcon.Territory, MfdRailGroup.War, 0);
                case "MIS": return new MfdRailEntry(code, "MISSIONS", AvIcon.Clipboard, MfdRailGroup.War, 1);
                case "OPS": return new MfdRailEntry(code, "SUPPORT", AvIcon.CallDown, MfdRailGroup.War, 2);
                case "FAC": return new MfdRailEntry(code, "FACTION", AvIcon.Crest, MfdRailGroup.War, 3);
                case "BDF": return new MfdRailEntry(code, "BOSCALI HQ", AvIcon.Crest, MfdRailGroup.War, 4);
                case "PALA": return new MfdRailEntry(code, "PALA HQ", AvIcon.Crest, MfdRailGroup.War, 5);
                case "EVN": return new MfdRailEntry(code, "EVENTS", AvIcon.Burst, MfdRailGroup.War, 6);
                case "COM": return new MfdRailEntry(code, "COMMS", AvIcon.Headset, MfdRailGroup.Map, 0);
                case "MAP": return new MfdRailEntry(code, "MAP", AvIcon.Map2, MfdRailGroup.Map, 1);
                case "TGT": return new MfdRailEntry(code, "TARGETS", AvIcon.Designator, MfdRailGroup.Map, 2);
                case "DRN": return new MfdRailEntry(code, "DRONES", AvIcon.Drone, MfdRailGroup.Map, 3);
                case "SET": return new MfdRailEntry(code, "SETTINGS", AvIcon.AdjustmentsHorizontal, MfdRailGroup.System, 0);
                case "ENV": return new MfdRailEntry(code, "WEATHER", AvIcon.Cloud, MfdRailGroup.System, 1);
                case "RAD": return new MfdRailEntry(code, "RADIO", AvIcon.Radio, MfdRailGroup.System, 2);
                case "MFD": return new MfdRailEntry(code, "DISPLAY", AvIcon.Focus2, MfdRailGroup.System, 3);

                case "MISC": return new MfdRailEntry(code, "EXTRAS", AvIcon.Stack2, MfdRailGroup.System, 999);
                default: return new MfdRailEntry(code, null, NeutralGlyph, MfdRailGroup.Aux, 0);
            }
        }

        public static bool OffRail(string code) => code == "HUD";

        public static string GroupName(MfdRailGroup group)
        {
            switch (group)
            {
                case MfdRailGroup.Sortie: return "SORTIE";
                case MfdRailGroup.War: return "WAR";
                case MfdRailGroup.Map: return "MAP";
                default: return "SYSTEM";
            }
        }

        public static string Sanitise(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || maxLength <= 0) return "";

            var builder = new StringBuilder(maxLength);
            bool pendingSpace = false;

            for (int i = 0; i < text.Length && builder.Length < maxLength; i++)
            {
                char c = text[i];

                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (c == '<' || c == '>' || char.IsControl(c)) continue;

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                    if (builder.Length >= maxLength) break;
                }

                builder.Append(char.ToUpperInvariant(c));
            }

            return builder.ToString().TrimEnd(' ');
        }
    }
}
