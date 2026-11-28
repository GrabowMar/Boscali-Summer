using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal enum StrBoardMode : byte
    {
        Operation, Proposals, Assessing, NoOpening, Reduced,
        StaffOff, HostLacksStaff, NoFaction, Waiting, NoAnswer,
    }

    internal enum StrInkRole : byte { Effort, Own, Hostile, Offered, Strike, Wave, Caution, Danger, Muted }

    internal enum StrTri : sbyte { Unknown = -1, No = 0, Yes = 1 }

    internal sealed class StrFrontRow
    {
        public StrItemId Id;

        public string Tag = "", Name = "";

        public float X = float.NaN, Z = float.NaN;

        public float Pressure = float.NaN, Trend = float.NaN;
        public bool Observed;

        public string PressureText = "—", TrendText = "", StatusText = "";
        public StrInkRole Ink;

        public StrItemId Offer;
        public string OfferText = "";

        public StrAct Redirect;
    }

    internal sealed class StrProposalRow
    {
        public StrItemId Id;

        public int ProposalId, Revision;

        public string Tag = "", KindText = "", Name = "", RiskText = "", Aim = "", WaveText = "";
        public TheaterOpKind Kind;
        public TheaterRisk Risk;

        public float X = float.NaN, Z = float.NaN, Radius, Pressure = float.NaN;
        public StrItemId Front;
        public bool Recommended;
        public StrTri WaveAffordable = StrTri.Unknown;

        public StrAct Pick;
    }

    internal struct StrGroupRow
    {
        public string Tag, DistanceText;
        public float X, Z, DistanceM;

        public byte Stage, Alive;
    }

    internal sealed class StrEffortView
    {
        public bool Live;
        public StrItemId Id;
        public int OperationId, Revision;
        public TheaterOpKind Kind;

        public string Tag = "", KindText = "", Name = "", FrontTag = "", PhaseText = "", PickedText = "";

        public int RouteSteps, RouteStep;
        public bool Alarm;

        public int LockSeconds = -1;
        public string LockText = "";
        public bool PickedByLocal, PickedByStaff;

        public string PickedBy = "";

        public float X = float.NaN, Z = float.NaN, OriginX = float.NaN, OriginZ = float.NaN, Radius;

        public float Pressure = float.NaN, Trend = float.NaN;
        public string PressureText = "—", TrendText = "";

        public bool Advancing;

        public string VehiclesText = "—", GroupsText = "—", MovementText = "—", EtaText = "—";
        public StrGroupRow[] Marks = new StrGroupRow[StrViewModel.MaxMarks];
        public int MarkCount;

        public StrAct Replan;
        public bool ReplanArmed;
    }

    internal sealed class StrSortieRow
    {
        public StrItemId Id;

        public int ContractId, PostId;

        public string Tag = "", ChipText = "", Title = "", DistanceText = "—", RewardText = "", TimeText = "—", StateText = "", ByText = "";
        public bool Offered, Active, SiteKnown;

        public float X = float.NaN, Z = float.NaN, Radius, Progress = float.NaN;
        public StrAct Accept;
    }

    internal sealed class StrPostRow
    {
        public StrItemId Id;
        public int PostId;

        public string Name = "", Role = "", Site = "", BountyText = "", TraitText = "", SeenText = "", Short = "";
        public bool Capped;
        public float X, Z;

        public StrItemId Ticket;
    }

    internal enum StrStaffMode : byte { Roster, Off, NoBoard }

    internal sealed class StrOfficerRow
    {
        public int Id, ParentId, Tier;
        public bool Own, Sealed;

        public string Rank = "", Name = "", Role = "", Site = "";

        public string Office = "";

        public string StatusText = "", SeenText = "";
        public StrInkRole Ink;

        public string[] Traits = { "", "", "" };
        public int TraitCount;

        public StrItemId Locate;
        public string LocateWhy = "";
        public Sprite Portrait;
    }

    internal sealed class StrStaffView
    {
        public StrStaffMode Mode;

        public string Head = "", Why = "", Do = "";
        public StrOfficerRow[] Own = new StrOfficerRow[StrViewModel.MaxOfficers], Enemy = new StrOfficerRow[StrViewModel.MaxOfficers];
        public int OwnCount, EnemyCount;

        public string OwnNote = "", EnemyNote = "";
    }

    internal sealed class StrWaveView
    {
        public bool Present;
        public int Credits, PerWave;

        public int Cost = -1, Pool = -1;
        public StrTri Affordable = StrTri.Unknown;

        public string StateText = "", GroupText = "", PoolText = "", LastText = "";
        public bool Held;

        public bool DepotKnown;
        public float DepotX, DepotZ;
    }

    internal sealed class StrSupplyRow
    {
        public string Name = "", Detail = "", CostText = "—", StateText = "";

        public float Cost;
        public int Cooldown = -1;
        public bool Ready;
    }

    internal sealed class StrSupplyView
    {
        public bool Known, Forbidden;
        public float Funds;

        public int DonateCooldown = -1;
        public string FundsText = "—", Note = "";
        public StrSupplyRow[] Rows = new StrSupplyRow[StrViewModel.MaxConvoys];
        public int RowCount;
    }

    internal struct StrTile
    {
        public string Key, Value, Caption, Help;

        public float Bar;
        public BoscaliSummer.Ui.Pure.AvState State;
    }

    internal struct StrBalance
    {
        public string Key, Text, Caption;
        public float Own, Middle, Hostile;
    }

    internal sealed class StrBanner
    {
        public bool Show;

        public string Chip = "", Head = "", Why = "", Do = "";

        public int CountSeconds = -1;
        public string CountLabel = "";
    }

    internal sealed class StrViewModel
    {
        public const int MaxProposals = 3, MaxFronts = 8, MaxSorties = 5, MaxPosts = 6, MaxMarks = 8, MaxOfficers = 8, MaxConvoys = 8;

        public int Revision;
        public StrBoardMode Mode;

        public bool Stale;

        public float AgeSeconds = float.NaN;
        public string AgeText = "—";
        public bool CanCommand, IsHost;

        public TheaterWarPosture Posture;

        public int SortieActiveCount, SortieActiveLimit;

        public bool SortiesLive, SortieActionPending, WarPending;

        public bool SortiesAvailable;
        public ulong LocalId;
        public string FactionCode = "";
        public StrBanner Banner = new StrBanner();
        public StrEffortView Effort = new StrEffortView();
        public StrProposalRow[] Proposals = new StrProposalRow[MaxProposals]; public int ProposalCount;
        public StrFrontRow[] Fronts = new StrFrontRow[MaxFronts]; public int FrontCount;
        public StrSortieRow[] Sorties = new StrSortieRow[MaxSorties]; public int SortieCount;

        public int SortieMore;
        public StrPostRow[] Posts = new StrPostRow[MaxPosts]; public int PostCount;
        public StrStaffView Staff = new StrStaffView();
        public StrWaveView Wave = new StrWaveView();
        public StrSupplyView Supply = new StrSupplyView();
        public StrTile[] Tiles = new StrTile[4];
        public StrBalance Sectors, Air, Ground, Airbases;
        public string RadarsText = "—", KnownAdText = "—", FrontText = "—", ContestedBasesText = "—";

        public int AlertLevel;
        public string AlertWord = "NOT MEASURED", AlertRule = "";

        public string FooterStatus = "", FooterNote = "";

        public StrItemId SelectedId, HoverId;
        public bool SelectionVanished;

        internal bool Built;
        internal int BuiltStamp;
        internal long BuiltSecond;
        internal bool BuiltNotice, BuiltArmed;
        internal StrUiState BuiltUi;
        internal int BuiltSince, BuiltAge, BuiltWait, BuiltPostsAge, BuiltCensusAge;
    }
}
