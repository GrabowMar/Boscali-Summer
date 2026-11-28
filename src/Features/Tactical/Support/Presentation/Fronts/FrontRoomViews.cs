using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal enum NetNodeState : byte { OutOfReach, InReach, Hopping, Held, Traced }

    internal struct NetNodeView
    {
        public int Id;
        public NodeKind Kind;
        public float X, Y;
        public NetNodeState State;

        public byte HopPct;

        public int FromNode;

        public int FromAnchor;
        public string Label;

        public string Handle;

        public string Owner;

        public string Reach;

        public float SourceKm;

        public string Place;

        public int Hops;

        public bool Own;
        public int AnchorAt;

        public bool Breached;
    }

    internal struct NetAnchorView
    {
        public AnchorKind Kind;
        public AnchorHealth Health;

        public bool Packing;
        public float X, Y;

        public float Reach;
        public string Label;

        public int LockLeft;

        public int Slot;
        public bool Breached;
    }

    internal enum InfraState : byte { Up, Damaged, Packing, Building, Lost }

    internal struct InfraCenterView
    {
        public int Slot;
        public string Name;
        public InfraState State;

        public float U, V;

        public string Place;

        public string Runs;

        public string Effect;
        public bool Breached;
        public ushort Row;
        public float Progress;
        public int BuildLeft;
    }

    internal struct InfraTruckView
    {
        public int Ordinal;
        public string Name;
        public InfraState State;
        public float U, V;

        public string Grid;

        public int InReach;
        public string InReachWord;

        public float Trace;
        public string TraceWord;
        public int LockLeft;
        public ushort Row;
        public float Progress;
        public int BuildLeft;
    }

    internal struct NetDossierView
    {
        public bool Has;
        public string Title, Handle, Stamp, Owner, Reach, Hold, Hop, Burn, Drop, Next;
        public AvState StampTone, NextTone;

        public int HopCost;
    }

    internal sealed class NetworkRoomView
    {
        public bool Active;

        public float MapKmW = 90f, MapKmH = 60f;

        public readonly List<NetNodeView> Nodes = new List<NetNodeView>(CyberWire.MaxNodes + CyberWire.MaxAnchors);
        public readonly List<NetAnchorView> Anchors = new List<NetAnchorView>(4);

        public const int OwnTruckId = -10, OwnCenterId = -20;
        public static int OwnId(AnchorKind kind, int slot) => (kind == AnchorKind.EwTruck ? OwnTruckId : OwnCenterId) - slot;

        public readonly List<InfraCenterView> Centers = new List<InfraCenterView>(FrontRules.DataCenterCap);
        public readonly List<InfraTruckView> Trucks = new List<InfraTruckView>(FrontRules.TruckCap);
        public FrontOfferView BuildCenter, DeployTruck, ZeroDay;

        public readonly List<MapGhostView> Ghosts = new List<MapGhostView>(FrontRules.MaxQueue);

        public int CentersUp, TrucksUp;

        public bool HasIntrusion;
        public byte Trace;
        public string Operator = "";
        public int YourHeld;
        public bool Hopping;
        public int HopLeft;

        public int EstTraceSeconds = -1;

        public bool Stale;
        public int AgeSeconds;

        public string Next = "";
        public AvState NextTone = AvState.Caution;

        public string ThreatWord = "", ThreatNote = "";

        public int Breaches;
        public bool CanPurge;
        public string PurgeLabel = "PURGE";

        public int HeldTotal, IntrusionCap, Sessions;
        public int SelectedId = -1;
        public NetDossierView Dossier;
        public bool CanHop, CanBurn, CanDrop;
        public string Meta = "";
    }

    internal struct SofCampView
    {
        public int Slot;

        public float X, Y;
        public AnchorHealth Health;
        public InfraState State;
        public string Name;

        public string Place;

        public string Holds;
        public ushort Row;
        public float Progress;
        public int BuildLeft;
    }

    internal struct SofFobView
    {
        public string State, Note;
        public AvState Tone;
        public bool Up, Queued;
        public ushort Row;
        public float Progress;
    }

    internal struct SofTeamView
    {
        public int Slot;
        public string Callsign, State, Mission, Flags, Eta;

        public string Codename;

        public string Control, Stamp;

        public string Home;
        public AvState Tone;
        public float X, Y, DestX, DestY, TargetX, TargetY;
        public bool HasDest, Lasing, Wounded, Selected, Present;

        public bool Locked;
        public byte Exposure, Ammo, Odds;
        public bool Helicopter;

        public byte VerbOn, VerbOnLatched;

        public string VerbNote;

        public bool Training, Building;
        public ushort Row;
        public float Progress;
        public int BuildLeft;
    }

    internal struct SofTargetView
    {
        public int Id;
        public TargetKind Kind;
        public AnchorSub Sub;

        public int Filter;
        public float X, Y;
        public bool Exploit, Resisted, Selected;

        public string Name, Grid, Tag;
        public AvState TagTone;
    }

    internal struct SofFieldView
    {
        public int Slot;
        public string Left, Right;
        public AvState Tone;
    }

    internal struct SofCrewView
    {
        public int Slot;
        public string Word, Help;
    }

    internal struct SofHeldView
    {
        public int Id;
        public float X, Y, SecondsLeft;
        public string Name;
    }

    internal struct SofMissionView
    {
        public MissionKind Kind;
        public string Name, Odds, Note;
        public int Ap;

        public bool Valid, Exploit, Best;
    }

    internal sealed class ShadowRoomView
    {
        public bool Active;

        public readonly List<SofCampView> Camps = new List<SofCampView>(CampRules.MaxCamps);

        public readonly List<MapGhostView> Ghosts = new List<MapGhostView>(FrontRules.MaxQueue);
        public SofFobView Fob;

        public int CampsUp, TeamsUp;

        public int Afield;

        public readonly List<SofTeamView> Teams = new List<SofTeamView>(4);
        public readonly List<SofTargetView> Targets = new List<SofTargetView>(SofWire.MaxTargets);
        public readonly List<SofHeldView> Held = new List<SofHeldView>(4);
        public readonly List<NetPoint> Enemies = new List<NetPoint>(4);

        public readonly List<string> EnemyMark = new List<string>(4);

        public int Near;
        public string QrfLine = "", SweepLabel = "SWEEP";
        public AvState QrfTone = AvState.Inert;
        public bool CanSweep;
        public int TeamCap;

        public int SelectedSlot = -1;
        public int SelectedTargetId;
        public string Meta = "";

        public bool HasPoint;
        public float PointU, PointV;
        public int PointId;

        public string Reason = "";

        public readonly List<SofFieldView> Field = new List<SofFieldView>(4);
        public string FieldNote = "";

        public readonly List<SofMissionView> Missions = new List<SofMissionView>(5);
        public readonly List<SofCrewView> Crew = new List<SofCrewView>(4);
        public string SendWhy = "", GoIn = "", Helo = "";

        public string FileTab = "", FileA = "", FileB = "", FileC = "", FileD = "";

        public int AimSeen, PickedId;
        public TargetKind PickedKind;
        public AnchorSub PickedSub;
        public float PickedX, PickedZ;
    }

    internal struct NetPoint { public float X, Y; }
}
