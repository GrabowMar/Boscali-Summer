using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Progression.Runtime
{
    internal readonly struct PerkDefinition
    {
        public const byte PickCost = 1;

        public readonly byte Id;
        public readonly string Lane;
        public readonly byte Grade;
        public readonly string Name;
        public readonly string Description;
        public readonly byte Cost;

        public readonly string Icon;

        public PerkDefinition(byte id, string lane, byte grade, string name, string description, string icon)
        {
            Id = id;
            Lane = lane;
            Grade = grade;
            Name = name;
            Description = description;
            Cost = grade == 1 ? (byte)0 : PickCost;
            Icon = icon;
        }
    }

    internal static class PerkCatalog
    {
        public const string Qualifications = "OPS SKILLS";

        public const string Space = "SPACE";
        public const string Cyber = "CYBER";
        public const string Sof = "SOF";

        public static readonly string[] Lanes = { Space, Cyber, Sof };

        public const int MaximumDepth = 6;

        public static readonly PerkDefinition[] All =
        {
            new PerkDefinition(0, Space, 1, "RECON PASS", "OPTICAL: one sweep reveals your satellite's circle.", "Satellite"),
            new PerkDefinition(1, Space, 2, "SAT CAMERA", "OPTICAL: hold the camera on a target.", "Camera"),
            new PerkDefinition(2, Space, 3, "OVERWATCH", "RADAR: follow moving units for 60 s.", "Eye"),
            new PerkDefinition(3, Space, 4, "STARFALL", "KINETIC: 3-5 small rods walked in a line.", "Burst"),
            new PerkDefinition(4, Space, 5, "ORBITAL ROD", "KINETIC: one big rod, 420 m blast.", "Bomb"),
            new PerkDefinition(5, Space, 6, "4TH MODULE SLOT", "Capstone: carry every module at once.", "Settings"),

            new PerkDefinition(6, Cyber, 1, "ELINT SWEEP", "Reveal enemy radars in your truck's reach.", "RadarDish"),
            new PerkDefinition(7, Cyber, 2, "DECOY BARRAGE", "Flares meet missiles fired at you.", "Formation"),
            new PerkDefinition(8, Cyber, 3, "RADAR BLIND", "Jam one radar deep.", "EyeOff"),
            new PerkDefinition(9, Cyber, 4, "SIPHON", "Steal enemy front funds.", "Coins"),
            new PerkDefinition(10, Cyber, 5, "SAM NET DOWN", "A whole SAM net goes dark.", "WaveSine"),
            new PerkDefinition(11, Cyber, 6, "EMP", "Capstone: a high-altitude burst blinds radars wide.", "Broadcast"),

            new PerkDefinition(12, Sof, 1, "JTAC LASE", "Your team lases targets for your bombs.", "Crosshair"),
            new PerkDefinition(13, Sof, 2, "RECON TEAM", "Your team reveals what is around it.", "MapPin"),
            new PerkDefinition(14, Sof, 3, "FORTIFY", "Dig in a held town.", "Shield"),
            new PerkDefinition(15, Sof, 4, "SABOTAGE STRIKE", "Your team destroys a revealed site.", "Skull"),
            new PerkDefinition(16, Sof, 5, "DIRECT ACTION", "Raid a site from where the team stands.", "Building"),
            new PerkDefinition(17, Sof, 6, "TIER ONE", "Capstone: missions +20% odds, exposure rises at half rate.", "Territory")
        };

        public static byte PrerequisiteOf(byte id) =>
            IsDefined(id) && All[id].Grade > 1 ? (byte)(id - 1) : PerkView.NoPrerequisite;

        public static bool IsDefined(byte id) => id < All.Length;

        public static PerkDefinition Get(byte id)
        {
            if (!IsDefined(id)) throw new ArgumentOutOfRangeException(nameof(id));
            return All[id];
        }
    }

    internal static class PerkPoints
    {
        public static int Earned(int score, int scorePerPoint, int maximumPoints)
        {
            int cap = Math.Min(Math.Max(0, maximumPoints), PerkCatalog.MaximumDepth);
            if (scorePerPoint <= 0 || cap <= 0) return 0;

            long remaining = Math.Max(0, score);
            long next = scorePerPoint;
            int picks = 0;
            while (picks < cap && remaining >= next)
            {
                remaining -= next;
                picks++;
                next += scorePerPoint;
            }
            return picks;
        }

        public static int EarnedForPilot(int score, int origin, int scorePerPoint, int maximumPoints, int bonus)
        {
            int pilotScore = Math.Max(0, Math.Max(0, score) - Math.Max(0, origin));
            int scorePoints = Earned(pilotScore, scorePerPoint, Math.Min(20, maximumPoints));
            return Math.Min(20, scorePoints + Math.Max(0, Math.Min(20, bonus)));
        }

        public static int RemainingToNext(int score, int scorePerPoint)
        {
            if (scorePerPoint <= 0) return -1;

            long remaining = Math.Max(0, score);
            long next = scorePerPoint;
            for (int grade = 0; grade < PerkCatalog.MaximumDepth; grade++)
            {
                if (remaining < next) return (int)Math.Min(int.MaxValue, next - remaining);
                remaining -= next;
                next += scorePerPoint;
            }
            return -1;
        }
    }

    internal sealed class PerkState
    {
        public uint Mask { get; private set; }

        public PerkState(uint mask = 0u) => Mask = mask;

        public int SpentPoints
        {
            get
            {
                int spent = 0;
                for (int i = 0; i < PerkCatalog.All.Length; i++)
                    if (Has(PerkCatalog.All[i].Id)) spent += PerkCatalog.All[i].Cost;
                return spent;
            }
        }

        public int AvailablePoints(int earnedPoints) => Math.Max(0, earnedPoints - SpentPoints);

        public bool Has(byte id) =>
            PerkCatalog.IsDefined(id) && (PerkCatalog.All[id].Grade == 1 || (Mask & (1u << id)) != 0u);

        public int GradeOf(string lane)
        {
            int grade = 0;
            for (int i = 0; i < PerkCatalog.All.Length; i++)
            {
                PerkDefinition definition = PerkCatalog.All[i];
                if (definition.Lane == lane && definition.Grade > grade && Has(definition.Id)) grade = definition.Grade;
            }
            return grade;
        }

        public bool PrerequisiteMet(byte id) =>
            PerkCatalog.IsDefined(id) &&
            (PerkCatalog.PrerequisiteOf(id) == PerkView.NoPrerequisite ||
             Has(PerkCatalog.PrerequisiteOf(id)));

        public byte BlockOf(byte id, int earnedPoints)
        {
            if (!PerkCatalog.IsDefined(id) || Has(id)) return PerkView.BlockNone;
            PerkDefinition definition = PerkCatalog.Get(id);
            if (!PrerequisiteMet(id)) return PerkView.BlockGrade;
            return AvailablePoints(earnedPoints) >= definition.Cost
                ? PerkView.BlockNone
                : PerkView.BlockPoints;
        }

        public bool CanUnlock(byte id, int earnedPoints) =>
            PerkCatalog.IsDefined(id) && !Has(id) &&
            BlockOf(id, earnedPoints) == PerkView.BlockNone;

        public bool TryUnlock(byte id, int earnedPoints)
        {
            if (!CanUnlock(id, earnedPoints)) return false;
            Mask |= 1u << id;
            return true;
        }

        public bool ForceUnlock(byte id)
        {
            if (!PerkCatalog.IsDefined(id) || Has(id)) return false;
            Mask |= 1u << id;
            return true;
        }
    }
}
