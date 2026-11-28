using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal enum EconomyPolicy : byte { Civilian, Balanced, War }

    internal enum PriorityPolicy : byte { Air, Balanced, Ground }

    internal enum Doctrine : byte { None, TotalWar, Fortress, Shadow }

    internal enum LineKind : byte { Idle, Aircraft, Vehicle, Construction }

    internal enum NationOutcome : byte
    {
        Ok, Off, Locked, NotOpen, NoFunds, NoSlot, NoSite, Busy, Unknown, NotMember, NotProduced, NoSupport,
    }

    internal enum NationVerb : byte
    {
        Economy,

        Priority,

        Line,

        Unpin,
        Build,

        Answer,

        Decide,
    }

    internal struct PlantView
    {
        public int Id;
        public LineKind Kind;

        public int Row;
        public bool Pinned;

        public float NextIn;
        public float Interval;
        public float Health01;

        public bool Raided;

        public float X, Z;
    }

    internal struct StockView
    {
        public string Name;
        public string Code;
        public bool Aircraft;
        public int Count, Target;
    }

    internal struct SupportMove
    {
        public float Delta;
        public string Text;
        public float Age;
    }

    internal sealed class NationView
    {
        public int Slots;
        public float Output = 1f, Stability = 50f, Funds, FactoryCost;
        public EconomyPolicy Economy = EconomyPolicy.Balanced;
        public PriorityPolicy Priority = PriorityPolicy.Balanced;
        public float EconomyLock, PriorityLock;
        public bool Building;
        public float BuildLeft, BuildTotal;
        public int Escalation;
        public readonly List<PlantView> Plants = new List<PlantView>(12);
        public readonly List<StockView> Stock = new List<StockView>(24);

        public float WarSupport = 40f;

        public readonly List<SupportMove> Moves = new List<SupportMove>(4);
        public Doctrine Doctrine;

        public int Rank;
        public float DoctrineAge = -1f;
        public string DoctrineBy = "";

        public byte PostureFloor, PostureCeiling = 2;

        public int JetsDelta;

        public readonly float[] Cooldown = new float[Decisions.Count], InForce = new float[Decisions.Count];

        public int Decided = -1, DecidedSerial;
        public string DecidedBy = "";
        public float DecidedAge;

        public string EnemyName = "", EnemyIntel = "";
        public Doctrine EnemyDoctrine;
        public int EnemyRank, EnemyDecided = -1, EnemyDecidedSerial;
        public float EnemyWarSupport = 40f, EnemyDecidedAge, EnemyDecidedLeft;

        public int CabinetSerial, CabinetId = -1, CabinetStaff, CabinetChosen = -1;
        public string CabinetPlace = "", CabinetChosenBy = "";
        public float CabinetLeft;
    }
}
