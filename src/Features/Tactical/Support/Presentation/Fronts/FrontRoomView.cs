using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal struct FrontQueueView
    {
        public ProgrammeId Id;

        public ushort Row;
        public string Name;
        public float Cost;

        public float Progress;
        public bool Building, Waiting;
        public int BuildLeft;

        public int BuildTotal;
    }

    internal struct FrontOfferView
    {
        public ProgrammeId Id;
        public byte Kind;
        public string Name;
        public float Cost;
        public int BuildSeconds;
        public string Refusal;
    }

    internal struct FrontPerkView
    {
        public SupportActionId Id;
        public int Rung;
        public string Name, Effect;

        public string Gate;
        public bool Unlocked;
        public int Price;

        public string Reason;
    }

    internal struct OrbitTrackView
    {
        public BirdKind Kind;
        public SatelliteBus Bus;
        public GeoBird Geo;
        public int TrackId;
        public bool Own, Alive;

        public float U, V;

        public float FromU, FromV, TargetU, TargetV;
        public bool Relocating;

        public float EtaSeconds, BurnCost;

        public float Fuel;

        public float Radius;

        public bool Overhead;
        public string Callsign, State;
        public AvState Tone;
        public string Orbit;

        public float FootprintKm;
        public bool Booked;
        public byte CollectionStatus;
        public float BookedU, BookedV, BookedAt;
    }

    internal struct OrbitSiteView
    {
        public float X, Y;
        public bool Own, Live, Rebuilding;
        public string Name, State;

        public string Grid, Cost;
    }

    internal struct PadView
    {
        public int Slot, Tier;

        public string Name;
        public bool Up, Building, Upgrading, Lost;

        public float U, V;

        public string Place;

        public string Links;
        public ushort Row;
        public float Progress;
        public int BuildLeft;
    }

    internal struct FleetCardView
    {
        public int Kind;
        public SatelliteBus Bus;
        public string Callsign;

        public string State;
        public AvState Tone;

        public bool Up;

        public float Fuel;

        public string Covers;

        public string Perk;
        public bool CanRelocate;
        public FrontOfferView Launch;
    }

    internal struct HostileBirdView
    {
        public int Kind, Id;

        public string Word;
    }

    internal struct CollectionReportView
    {
        public int ContactId;
        public bool CanSend;
        public float FreshUntil;
        public string Title, Grid, Summary, SendRefusal;
    }

    internal struct MapGhostView
    {
        public float U, V, Radius;
        public string Label;
        public byte Kind;
    }

    internal enum AirbaseSide : byte { Neutral, Own, Enemy }

    internal struct AirbaseFix
    {
        public float X, Z;
        public string Name;
        public AirbaseSide Side;
    }

    internal struct MapAirbaseView
    {
        public float U, V;
        public string Name;
        public AirbaseSide Side;
    }

    internal sealed class FrontRoomView
    {
        public Front Front;
        public string Faction = "", Callsign = "", Dtg = "", Classification = "";

        public int Allocation;

        public int FundsRate;

        public float Now;
        public FrontRow Row = new FrontRow();

        public readonly int[] Shares = new int[FrontRules.FrontCount];

        public float FeedAge = -1f;
        public string FocusGrid = "";
        public readonly List<FrontQueueView> Queue = new List<FrontQueueView>(FrontWire.MaxQueue);
        public readonly List<FrontOfferView> Offers = new List<FrontOfferView>(4);
        public readonly List<FrontPerkView> Perks = new List<FrontPerkView>(8);

        public string PowerLine = "";

        public int Grade = 1;

        public readonly string[] Terms = { "", "", "" };

        public SpaceFeedView Feed = new SpaceFeedView();
        public CollectionReportView CollectionReport;
        public int IncomingBird = -1;
        public float IncomingSeconds, IncomingPassSeconds;
        public bool IncomingLaunched, IncomingClear;
        public int OutgoingTrackId;
        public float OutgoingSeconds;
        public bool OutgoingLaunched;
        public bool HasAim;
        public float AimU, AimV;
        public string AimGrid = "";
        public readonly List<OrbitTrackView> Birds = new List<OrbitTrackView>(6);
        public readonly List<OrbitSiteView> Sites = new List<OrbitSiteView>(6);
        public string Theatre = "";

        public bool HasFocus;
        public float FocusU, FocusV, TheatreKm;

        public readonly List<MapAirbaseView> Airbases = new List<MapAirbaseView>(MaxAirbases);
        public const int MaxAirbases = 24;

        public readonly List<PadView> Pads = new List<PadView>(FrontRules.PadCap);
        public readonly List<FleetCardView> Fleet = new List<FleetCardView>(FrontRules.BirdCap);
        public readonly List<HostileBirdView> Hostile = new List<HostileBirdView>(FrontRules.BirdCap);
        public FrontOfferView Asat;
        public readonly List<MapGhostView> Ghosts = new List<MapGhostView>(FrontWire.MaxQueue);

        public string CoverageGap = "";

        public int PadsUp, BirdsUp, BirdCap;
        public float CostScale = 1f;

        // SPACE tab (slot based): the mirrored OPS state (null until known) and the fleet rebuilt from it.
        public OpsStateData Ops;
        public readonly SpaceFleet Slots = new SpaceFleet();

        public readonly NetworkRoomView Network = new NetworkRoomView();
        public readonly ShadowRoomView Shadow = new ShadowRoomView();
    }
}
