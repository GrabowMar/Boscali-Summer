using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.C2;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts;

internal readonly struct MapFrame
{
    public readonly float W, H;
    public MapFrame(float w, float h) { W = Math.Max(1000f, w); H = Math.Max(1000f, h); }
    public float U(float x) => GeoSpace.U(x, W);
    public float V(float z) => GeoSpace.V(z, H);

    public float X(float u) => (u - 0.5f) * W;
    public float Z(float v) => (0.5f - v) * H;
}

internal struct FrontInputs
{
    public int Allocation;

    public float Trickle;

    public int[] Grades;
    public float Now, CostScale;
    public string Faction, Callsign;
    public DateTime Utc;
    public MapFrame Frame;

    public byte BirdsDown, BirdsLaunched;
    public int[] EnemyTrackIds;

    public bool[] HasBird;

    public GeoBird[] Geo, EnemyGeo;
    public OrbitCollection[] Collections;

    public bool AimKnown;
    public float AimU, AimV;
    public bool SpaceLinked;
    public SpaceFamilyState Family;
    public int RadarSeconds;
    public bool RadarUnavailable;

    public FrontWorld World;
    public bool WorldKnown;

    public float FobUntil;

    public IList<AirbaseFix> Airbases;

    public Func<SupportActionId, int> Price;
}

internal static partial class FrontViews
{
    public static readonly FrontRow Waiting = new FrontRow();
    public static bool IsWaiting(FrontRow r) => ReferenceEquals(r, Waiting);

    public const int Gone = -2;

    public static int PointId(float x, float z) => -SofCodes.PackPoint(x, z) - 1;

    public static bool TryPoint(int id, out float x, out float z)
    {
        x = z = 0f;
        return id < 0 && SofCodes.TryUnpackPoint(-id - 1, out x, out z);
    }

    private static readonly ProgrammeId[][] OfferSet =
    {
        new[] { ProgrammeId.UplinkSite, ProgrammeId.LaunchSatellite, ProgrammeId.Asat },
        new[] { ProgrammeId.DataCenter, ProgrammeId.EwTruck, ProgrammeId.ZeroDay },
        new[] { ProgrammeId.Camp, ProgrammeId.TrainTeam, ProgrammeId.Fob },
    };

    public static void Airbases(List<MapAirbaseView> into, IList<AirbaseFix> src, in MapFrame frame)
    {
        into.Clear();
        if (src == null) return;
        for (int i = 0; i < src.Count && into.Count < FrontRoomView.MaxAirbases; i++)
            into.Add(new MapAirbaseView { U = frame.U(src[i].X), V = frame.V(src[i].Z), Name = ShortName(src[i].Name), Side = src[i].Side });
    }

    public static string ShortName(string raw)
    {
        string s = (raw ?? "").Trim().ToUpperInvariant();
        if (s.StartsWith("AIRBASE ", StringComparison.Ordinal)) s = s.Substring(8).TrimStart();
        if (s.Length > 10) { int sp = s.IndexOf(' '); s = sp >= 3 && sp <= 10 ? s.Substring(0, sp) : s.Substring(0, 10); }
        return s;
    }

    public static void Common(FrontRoomView v, Front f, FrontStateData d, bool known, in FrontInputs c)
    {
        v.Front = f;
        v.Faction = c.Faction ?? "";
        v.Callsign = c.Callsign ?? "";
        v.Dtg = c.Utc.ToString("ddHHmm", System.Globalization.CultureInfo.InvariantCulture) + "Z" + c.Utc.ToString("MMMyy", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant();
        v.Allocation = c.Allocation;
        v.Now = c.Now;
        v.CostScale = c.CostScale;
        v.Theatre = "THEATRE " + (c.Frame.W / 1000f).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " x " + (c.Frame.H / 1000f).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " KM";
        Airbases(v.Airbases, c.Airbases, c.Frame);
        v.Queue.Clear(); v.Offers.Clear(); v.Perks.Clear();
        FrontRow row = known && d != null ? d.Fronts[(int)f] : Waiting;
        v.Row = row;

        v.FundsRate = IsWaiting(row) ? 0 : (int)Math.Round(Math.Min(c.Trickle * row.PriorityPct / 100f, Math.Max(0f, FrontRules.BudgetCap - row.Budget)));
        v.FocusGrid =row.HasFocus ? OpsKit.Grid(row.FocusX, row.FocusZ) : "";
        v.PowerLine = IsWaiting(row) ? "" : FrontSuperiority.PowerLine(row.Superiority);
        v.Grade = GradeOf(c, f);
        float stamp = known && d != null ? d.Now : c.Now;
        v.FeedAge = known && d != null ? Math.Max(0f, c.Now - d.Now) : -1f;
        for (int i = 0; i < v.Shares.Length; i++) v.Shares[i] = known && d != null ? d.Fronts[i].PriorityPct : 0;

        for (int i = 0; i < row.Queue.Count && v.Queue.Count < FrontWire.MaxQueue; i++)
        {
            FrontQueueRow q = row.Queue[i];
            RowPrice(q, c.CostScale, out float cost, out float build);
            build = Math.Max(1f, build);
            bool building = i == 0 && q.Percent >= 100 && !q.Waiting;
            int left = (int)Math.Max(0f, Math.Ceiling(q.BuildLeft - (building ? c.Now - stamp : 0f)));
            string rowName = FrontWords.Programme(q.Id, q.Kind);
            if (q.Id == ProgrammeId.UplinkSite && q.Slot >= 0 && q.Slot < SpaceProgression.MaxPads)
            {
                if (q.Upgrade)
                {
                    int curTier = 1;
                    if (SupportManager.Active != null)
                        foreach (OpsSiteRow sr in SupportManager.Active.OpsMirror.Sites)
                            if (sr.Slot == q.Slot && sr.Tier > 0) { curTier = sr.Tier; break; }
                    rowName = "UPGRADE " + FrontViews.SiteName(q.Slot) + " -> T" + Math.Min(SpaceProgression.MaxPadTier, curTier + 1);
                }
                else rowName = (q.Priority ? "REBUILD " : "BUILD ") + FrontViews.SiteName(q.Slot);
            }
            v.Queue.Add(new FrontQueueView
            {
                Id = q.Id, Row = q.Row, Name = rowName, Cost = cost, Building = building, Waiting = q.Waiting, BuildLeft = left, BuildTotal = (int)build,
                Progress = building ? Mathf.Clamp01(1f - left / build) : q.Percent / 100f
            });
        }

        QueuedCounts queued = FrontLadder.Queued(row.Queue);
        foreach (ProgrammeId id in OfferSet[(int)f])
        {
            byte kind = id == ProgrammeId.LaunchSatellite ? FrontLadder.FreeKind((c.WorldKnown ? c.World.BirdsUp : 0) | queued.Birds) : (byte)0;
            v.Offers.Add(Offer(f, id, kind, row, queued, c));
        }

        foreach (CallRow r in CallSheet.Rows)
        {
            if (r.Front != f) continue;
            int price = CallSheet.IsSatelliteNative(r.Id) ? 0 : c.Price != null ? c.Price(r.Id) : CallSheet.BasePrice(r.Tier);
            v.Perks.Add(new FrontPerkView
            {
                Id = r.Id, Rung = r.Grade, Name = r.Label, Effect = PerkEffect(r.Id), Price = price, Unlocked = CallGate.Open(r, v.Grade),
                Gate = FootprintGate(r.Id, c), Reason = PerkReason(r, v.Grade, price, c)
            });
        }
    }

    private static string PerkReason(in CallRow r, int grade, int price, in FrontInputs c)
    {
        if (!CallGate.Open(r, grade)) return CallGate.LockWord(r);
        int k = PerkBird(r.Id);
        if (k >= 0 && c.HasBird != null)
        {
            if ((c.BirdsDown & c.BirdsLaunched & (1 << k)) != 0) return "SATELLITE LOST · RELAUNCH IT";
            if (!c.HasBird[k]) return "NO " + GeoSpace.Names[k] + " SATELLITE · LAUNCH ONE";
        }
        return price > c.Allocation ? "NEEDS " + price + " AP · YOU HAVE " + c.Allocation : "";
    }

    internal static int GradeOf(in FrontInputs c, Front f) => c.Grades != null && (int)f < c.Grades.Length ? Math.Max(1, c.Grades[(int)f]) : 1;

    public static int Lean(FrontRow r, int term) => (r.Terms >> (2 * term)) & 3;

    public static void Terms(FrontRoomView v)
    {
        string[] t = v.Terms;
        switch (v.Front)
        {
            case Front.Space:
                t[0] = "SATELLITES UP " + v.BirdsUp + " / " + FrontRules.BirdCap;
                t[1] = "PADS LIVE " + v.PadsUp + " / " + FrontRules.PadCap;

                int jam = Lean(v.Row, 2);
                t[2] = "JAMMING THEIR SATELLITES · " + (jam == 1 ? "YES" : jam == 2 ? "NO · THEY JAM YOURS" : "NO");
                break;
            case Front.Cyber:
                NetworkRoomView n = v.Network;
                int live = 0;
                float trace = 0f;
                foreach (InfraCenterView c in n.Centers) if (c.State == InfraState.Up || c.State == InfraState.Damaged) live++;
                foreach (InfraTruckView k in n.Trucks)
                {
                    if (k.State == InfraState.Up || k.State == InfraState.Damaged) live++;
                    trace = Math.Max(trace, k.Trace);
                }
                t[0] = "ENEMY NODES HELD " + n.HeldTotal;
                t[1] = "DATA CENTERS + TRUCKS " + live;
                t[2] = n.Sessions == 0 ? "YOUR TRACE · NO SESSION" : "YOUR TRACE " + Mathf.RoundToInt(trace * 100f) + " %";
                break;
            default:
                ShadowRoomView s = v.Shadow;
                t[0] = "TEAMS IN THE FIELD " + s.Afield;
                t[1] = "BUILDINGS HELD " + s.Held.Count;
                t[2] = "CAMPS " + s.CampsUp + " / " + FrontRules.CampCap;
                break;
        }
    }

    private static FrontOfferView Offer(Front f, ProgrammeId id, byte kind, FrontRow row, in QueuedCounts queued, in FrontInputs c) => new FrontOfferView
    {
        Id = id, Kind = kind, Name = FrontWords.Programme(id, kind), Cost = FrontRules.Cost(id, c.CostScale), BuildSeconds = (int)FrontRules.BuildSeconds(id),
        Refusal = IsWaiting(row) ? "WAITING FOR THE HOST" : Refusal(f, id, kind, row, queued, c)
    };

    public static string Refusal(Front f, ProgrammeId id, byte kind, FrontRow row, in QueuedCounts queued, in FrontInputs c)
    {
        int normal = 0;
        foreach (FrontQueueRow q in row.Queue) if (!q.Priority) normal++;
        if (normal >= FrontRules.MaxQueue) return FrontWords.Refusal(FrontOutcome.QueueFull, f);
        return c.WorldKnown ? FrontWords.Refusal(FrontLadder.Check(f, id, kind, c.World, queued), f) : "";
    }

    // Launch and pad rows are priced per kind+bus / per pad or rebuild, the way FrontService enqueues them.
    private static void RowPrice(in FrontQueueRow q, float scale, out float cost, out float build)
    {
        if (q.Id == ProgrammeId.LaunchSatellite && GeoSpace.TryUnpackLaunch(q.Kind, out BirdKind bird, out SatelliteBus bus))
        { cost = SpaceProgression.Cost(bird, bus, scale); build = SpaceProgression.BuildSeconds(bird, bus); return; }
        if (q.Id == ProgrammeId.UplinkSite && q.Slot >= 0 && q.Slot < SpaceProgression.MaxPads)
        {
            if (q.Upgrade)
            {
                int curTier = 1;
                if (SupportManager.Active != null)
                    foreach (OpsSiteRow s in SupportManager.Active.OpsMirror.Sites)
                        if (s.Slot == q.Slot && s.Tier > 0) { curTier = s.Tier; break; }
                int nextTier = Math.Min(SpaceProgression.MaxPadTier, curTier + 1);
                cost = SpaceProgression.PadUpgradePrice(nextTier, scale);
                build = SpaceProgression.PadUpgradeSeconds(nextTier);
                return;
            }
            if (q.Priority) { cost = SpaceProgression.RebuildPrice(q.Slot, scale); build = SpaceProgression.RebuildSeconds; return; }
            bool firstPad1 = q.Slot == 0;
            if (SupportManager.Active != null) foreach (OpsSiteRow s in SupportManager.Active.OpsMirror.Sites) firstPad1 &= s.Slot != 0 || s.State == SiteState.Building;
            cost = SpaceProgression.PadPrice(q.Slot, firstPad1, scale); build = SpaceProgression.PadSeconds(q.Slot); return;
        }
        cost = FrontRules.Cost(q.Id, scale); build = FrontRules.BuildSeconds(q.Id);
    }

    public static bool World(Front f, OpsStateData ops, CyberStateData cyber, SofStateData sof, float now, out FrontWorld w)
    {
        w = default;
        if (ops != null)
        {
            foreach (OpsSiteRow s in ops.Sites) if (PadUp(s.State)) w.PadsLive++;
            w.FleetLaunches = true; // the host fleet refuses pads and launches; the legacy client math would misjudge 9 slots
            w.BirdsUp = (byte)(~ops.BirdsDown(now) & ((1 << SpaceRules.BirdCount) - 1));
            foreach (OpsRow r in ops.Rows) w.FobUp |= r.Domain == OpDomain.Sof && r.Kind == OpKind.Fob && r.State == OpState.Done && r.EndsAt > now;
        }
        if (cyber != null)
            foreach (CyberAnchorRow a in cyber.Anchors)
                if (a.Health != AnchorHealth.Down) { if (a.Kind == AnchorKind.DataCenter) w.DataCentersLive++; else w.TrucksLive++; }
        if (sof != null)
        {
            foreach (SofCampRow cr in sof.Camps) if (cr.Health != AnchorHealth.Down) w.CampsLive++;
            w.Teams = sof.Teams.Count;
            w.HasHeldBuilding = sof.Held.Count > 0;
        }
        return f == Front.Space ? ops != null : f == Front.Cyber ? cyber != null : sof != null;
    }

    public static int PerkBird(SupportActionId id) =>
        id == SupportActionId.SatCamera ? 0 : id == SupportActionId.Recon || id == SupportActionId.Overwatch ? 1 : id == SupportActionId.Artillery || id == SupportActionId.Starfall ? 2 : -1;

    public static string FootprintGate(SupportActionId id, in FrontInputs c)
    {
        int k = PerkBird(id);
        if (k < 0 || !c.AimKnown || c.HasBird == null || !c.HasBird[k] || (c.BirdsDown & (1 << k)) != 0) return "";
        GeoBird bird = GeoOf(c.Geo, k, true);
        return bird.Covers(c.Now, c.AimU, c.AimV, GeoSpace.Footprint(Kinds[k], bird.Bus)) ? "" : SupportWords.OutsideFootprint(GeoSpace.Names[k]);
    }

    public static string PerkEffect(SupportActionId id)
    {
        switch (id)
        {
            case SupportActionId.Recon: return "RADAR bird scans the aim, reveals.";
            case SupportActionId.SatCamera: return "OPTICAL bird images the aim.";
            case SupportActionId.Prsm: return "Ballistic missile strike on the aim.";
            case SupportActionId.Cruise: return "Salvo of guided cruise missiles.";
            case SupportActionId.Artillery: return "Kinetic rod with terminal laser guidance. 40% hit chance without a laser.";
            case SupportActionId.Overwatch: return "Radar follows movers near the aim.";
            case SupportActionId.Starfall: return "3 to 5 small rods in a line.";
            case SupportActionId.Siphon: return "Takes funds from enemy budgets.";
            case SupportActionId.DirectAction: return "Team raids a SAM, radar or anchor.";
            case SupportActionId.ElintSweep: return "Finds emitting enemy ground radars.";
            case SupportActionId.FlareMissile: return "Flare barrage against inbound fire.";
            case SupportActionId.RadarBlind: return "Blinds the enemy radar at the aim.";
            case SupportActionId.SamNetDown: return "Takes a revealed SAM net offline.";
            case SupportActionId.Emp: return "Electromagnetic pulse over the aim.";
            case SupportActionId.JtacMark: return "Team laser mark for any call.";
            case SupportActionId.ReconTeam: return "Team reveals a circle at the aim.";
            case SupportActionId.Fortify: return "Defenders reinforce a held zone.";
            case SupportActionId.SabotageStrike: return "Team sabotage of an enemy anchor.";
            default: return "";
        }
    }

    private static readonly BirdKind[] Kinds = { BirdKind.Optical, BirdKind.Radar, BirdKind.Kinetic };
    private static readonly string[] Names = { "DARKSTAR", "WATCHTOWER", "SPEARPOINT" };

    internal static float[] Reach => GeoSpace.Reach;
    private static readonly float[] OwnU = { 0.38f, 0.55f, 0.46f }, OwnV = { 0.42f, 0.58f, 0.50f }, FoeU = { 0.74f, 0.66f, 0.84f }, FoeV = { 0.26f, 0.40f, 0.22f };

    internal static GeoBird GeoOf(GeoBird[] src, int k, bool own) =>
        src != null && k < src.Length ? src[k] : new GeoBird(own ? OwnU[k] : FoeU[k], own ? OwnV[k] : FoeV[k], 100f);

    internal static string BirdCallsign(int k) => Names[k];

    private static OrbitTrackView Track(int k, bool own, in GeoBird g, in FrontInputs c, FrontRoomView v)
    {
        g.Project(c.Now, out float u, out float w);
        float radius = own ? GeoSpace.Footprint(Kinds[k], g.Bus) : 0f;
        OrbitCollection collection = own && c.Collections != null && k < c.Collections.Length ? c.Collections[k] : default;
        return new OrbitTrackView
        {
            Kind = Kinds[k], Bus = g.Bus, Geo = g, Own = own, U = u, V = w, FromU = g.FromU, FromV = g.FromV, TargetU = g.ToU, TargetV = g.ToV,
            Relocating = g.Moving(c.Now), EtaSeconds = g.Eta(c.Now), BurnCost = g.BurnCost, Fuel = g.Fuel, Radius = radius,
            Overhead = own && v.HasFocus && g.Covers(c.Now, v.FocusU, v.FocusV, radius),
            FootprintKm = radius * v.TheatreKm,
            Booked = collection.Status == OrbitCollection.Queued, CollectionStatus = collection.Status,
            BookedU = collection.U, BookedV = collection.V, BookedAt = collection.At,
        };
    }

    public static void Orbit(FrontRoomView v, in FrontInputs c)
    {
        v.Birds.Clear(); v.Sites.Clear();
        v.TheatreKm = c.Frame.W / 1000f;
        v.HasFocus = v.Row != null && v.Row.HasFocus && !IsWaiting(v.Row);
        v.FocusU = v.HasFocus ? c.Frame.U(v.Row.FocusX) : 0.5f; v.FocusV = v.HasFocus ? c.Frame.V(v.Row.FocusZ) : 0.5f;
        v.HasAim = c.AimKnown;
        v.AimU = c.AimU; v.AimV = c.AimV;
        v.AimGrid = c.AimKnown ? OpsKit.Grid(c.Frame.X(c.AimU), c.Frame.Z(c.AimV)) : "";
        Sites(v, c);
        for (int k = 0; k < Kinds.Length; k++)
        {
            bool has = c.HasBird != null && c.HasBird[k], lost = (c.BirdsDown & c.BirdsLaunched & (1 << k)) != 0;
            if (!has && !lost) continue;
            OrbitTrackView b = Track(k, true, GeoOf(c.Geo, k, true), c, v);
            string word = C2Orbit.BirdState(Kinds[k], c.SpaceLinked, has, c.Family, c.RadarSeconds, c.RadarUnavailable, out C2Tone tone);
            AvState state = C2Kit.StateOf(tone);
            if (lost) { word = "LOST · RELAUNCH IT"; state = AvState.Danger; }
            b.Alive = has && !lost; b.Overhead &= b.Alive; b.Callsign = Names[k]; b.State = word; b.Tone = state;
            b.Orbit = b.Geo.Orbital ? b.Geo.AltitudeKm.ToString("0", NetFmt) + " KM · " + b.Geo.InclinationDeg.ToString("0.0", NetFmt) + "°" : "";
            v.Birds.Add(b);
        }
        for (int k = 0; c.EnemyTrackIds != null && k < Kinds.Length && k < c.EnemyTrackIds.Length; k++)
        {
            if (c.EnemyTrackIds[k] <= 0) continue;
            OrbitTrackView b = Track(k, false, GeoOf(c.EnemyGeo, k, false), c, v);
            b.TrackId = c.EnemyTrackIds[k];
            b.Alive = true; b.Callsign = "T" + b.TrackId + " · " + GeoSpace.Names[k]; b.State = "COARSE TRACK"; b.Tone = AvState.Danger;
            v.Birds.Add(b);
        }
        Satellites(v, c, SupportManager.Active != null ? SupportManager.Active.OpsMirror.Sites : null);
    }
}

internal static partial class FrontViews
{
    private const float BreachMatchMetres = 1500f;

    private static bool Breached(CyberStateData s, float x, float z)
    {
        foreach (CyberBreachRow b in s.Breaches) if (b.Kind == NodeKind.DataCenter && Dist(b.X, b.Z, x, z) <= BreachMatchMetres) return true;
        return false;
    }

    private static void Infrastructure(FrontRoomView v, in FrontInputs c, CyberStateData s)
    {
        NetworkRoomView n = v.Network;
        n.Centers.Clear(); n.Trucks.Clear(); n.Ghosts.Clear();
        QueuedCounts queued = FrontLadder.Queued(v.Row.Queue);
        n.BuildCenter = Offer(Front.Cyber, ProgrammeId.DataCenter, 0, v.Row, queued, c);
        n.DeployTruck = Offer(Front.Cyber, ProgrammeId.EwTruck, 0, v.Row, queued, c);
        n.ZeroDay = Offer(Front.Cyber, ProgrammeId.ZeroDay, 0, v.Row, queued, c);
        MapFrame f = c.Frame;
        int dcPresent = 0, dcDown = 0, dcTaken = 0, trPresent = 0, trDown = 0, trTaken = 0, dcN = 0, trN = 0;
        for (int i = 0; s != null && i < s.Anchors.Count; i++)
        {
            CyberAnchorRow a = s.Anchors[i];
            bool down = a.Health == AnchorHealth.Down;
            if (a.Kind == AnchorKind.EwTruck) { trPresent |= 1 << trN; if (down) trDown |= 1 << trN; trN++; }
            else { dcPresent |= 1 << dcN; if (down) dcDown |= 1 << dcN; dcN++; }
        }
        for (int i = 0; i < v.Queue.Count; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            if (q.Id != ProgrammeId.DataCenter && q.Id != ProgrammeId.EwTruck) continue;
            bool truck = q.Id == ProgrammeId.EwTruck;
            int slot = truck ? FrontLadder.AnchorSlot(trPresent, trDown, ref trTaken, FrontRules.TruckCap) : FrontLadder.AnchorSlot(dcPresent, dcDown, ref dcTaken, FrontRules.DataCenterCap);
            if (slot < 0) continue;
            FrontQueueView qv = v.Queue[i];
            float u = q.HasPoint ? f.U(q.X) : -1f, vv = q.HasPoint ? f.V(q.Z) : -1f;
            string clock = qv.Building ? FrontPanels.Clocked("", qv.BuildLeft) : Pct(qv.Progress);
            if (truck)
            {
                var t = new InfraTruckView { Ordinal = slot, Name = TruckTag(slot), State = InfraState.Building, U = u, V = vv, Grid = q.HasPoint ? "GRID " + OpsKit.Grid(q.X, q.Z) : "AUTO PLACE",
                    InReachWord = "", TraceWord = "", Row = qv.Row, Progress = qv.Progress, BuildLeft = qv.BuildLeft };
                n.Trucks.Add(t);
                if (q.HasPoint) n.Ghosts.Add(new MapGhostView { U = u, V = vv, Kind = (byte)AnchorKind.EwTruck, Label = t.Name + " · " + clock });
            }
            else
            {
                var d = new InfraCenterView { Slot = slot, Name = "DC-" + (slot + 1), State = InfraState.Building, U = u, V = vv, Place = q.HasPoint ? PlaceOf(q.X, q.Z, c) : "AUTO PLACE",
                    Runs = "", Effect = "", Row = qv.Row, Progress = qv.Progress, BuildLeft = qv.BuildLeft };
                n.Centers.Add(d);
                if (q.HasPoint) n.Ghosts.Add(new MapGhostView { U = u, V = vv, Kind = (byte)AnchorKind.DataCenter, Label = d.Name + " · " + d.Place + " · " + clock });
            }
        }
        dcN = trN = 0;
        string effect = "CUTS YOUR TRACE ×" + CyberRules.DataCenterTraceFactor.ToString("0.0#", NetFmt);
        for (int i = 0; s != null && i < s.Anchors.Count; i++)
        {
            CyberAnchorRow a = s.Anchors[i];
            bool down = a.Health == AnchorHealth.Down;
            InfraState st = down ? InfraState.Lost : a.Packing ? InfraState.Packing : a.Health == AnchorHealth.Damaged ? InfraState.Damaged : InfraState.Up;
            if (a.Kind == AnchorKind.DataCenter)
            {
                int slot = dcN++;
                if ((dcTaken & (1 << slot)) != 0) continue;
                n.Centers.Add(new InfraCenterView { Slot = slot, Name = "DC-" + (slot + 1), State = st, U = f.U(a.X), V = f.V(a.Z), Place = PlaceOf(a.X, a.Z, c), Runs = down ? "" : "IDLE",
                    Effect = down ? "" : effect, Breached = !down && Breached(s, a.X, a.Z) });
                continue;
            }
            int ord = trN++;
            if ((trTaken & (1 << ord)) != 0) continue;
            float reach = down || a.Packing ? 0f : AnchorRules.Reach(a.Health);
            int inReach = 0;
            foreach (CyberNodeRow nd in s.Nodes) if (reach > 0f && CyberGraph.InReach(a.X, a.Z, nd.X, nd.Z, reach)) inReach++;
            int trace = -1;
            bool mine = false;
            foreach (CyberIntrusionRow x in s.Intrusions) if (x.Truck == ord && x.Trace > trace) { trace = x.Trace; mine = x.Own; }
            n.Trucks.Add(new InfraTruckView
            {
                Ordinal = ord, Name = TruckTag(ord), State = st, U = f.U(a.X), V = f.V(a.Z), Grid = "GRID " + OpsKit.Grid(a.X, a.Z), InReach = inReach,
                InReachWord = reach <= 0f ? "OFFLINE · NO REACH" : inReach + " ENEMY NODE" + (inReach == 1 ? "" : "S") + " IN REACH · " + Km(reach) + " KM",
                Trace = Math.Max(0, trace) / 100f, TraceWord = trace < 0 ? "NO SESSION ON IT" : "TRACE " + trace + " % · " + (mine ? "YOUR SESSION" : "ALLY SESSION"),
                LockLeft = a.LockUntil > c.Now ? (int)Math.Ceiling(a.LockUntil - c.Now) : 0
            });
        }
        n.Centers.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        n.Trucks.Sort((a, b) => a.Ordinal.CompareTo(b.Ordinal));

        n.CentersUp = n.TrucksUp = 0;
        int pairedMask = 0;
        for (int t = 0; t < n.Trucks.Count; t++)
        {
            InfraTruckView tv = n.Trucks[t];
            if (tv.State == InfraState.Building || tv.State == InfraState.Lost) continue;
            n.TrucksUp++;
            int best = -1;
            float bestD = float.MaxValue;
            for (int d = 0; d < n.Centers.Count; d++)
            {
                InfraCenterView cv = n.Centers[d];
                if ((pairedMask & (1 << d)) != 0 || (cv.State != InfraState.Up && cv.State != InfraState.Damaged)) continue;
                float du = (cv.U - tv.U) * f.W, dz = (cv.V - tv.V) * f.H, dd = du * du + dz * dz;
                if (dd < bestD) { bestD = dd; best = d; }
            }
            if (best < 0) continue;
            pairedMask |= 1 << best;
            InfraCenterView pc = n.Centers[best];
            pc.Runs = "RUNS " + tv.Name;
            n.Centers[best] = pc;
        }
        foreach (InfraCenterView cv in n.Centers) if (cv.State == InfraState.Up || cv.State == InfraState.Damaged) n.CentersUp++;
    }

    private static int TruckAnchor(List<NetAnchorView> anchors, int truckOrdinal)
    {
        int seen = 0;
        for (int i = 0; i < anchors.Count; i++)
        {
            if (anchors[i].Kind != AnchorKind.EwTruck) continue;
            if (seen++ == truckOrdinal) return i;
        }
        return -1;
    }

    private static string HolderOf(CyberStateData s, int nodeId)
    {
        foreach (CyberIntrusionRow x in s.Intrusions)
            if (x.Held != null && Array.IndexOf(x.Held, nodeId) >= 0) return (x.Operator ?? "").ToUpperInvariant();
        return "";
    }

    private static bool TryNode(CyberStateData s, int id, out CyberNodeRow row)
    {
        foreach (CyberNodeRow n in s.Nodes) if (n.Id == id) { row = n; return true; }
        row = default; return false;
    }
}

internal static partial class FrontViews
{
    internal static void Satellites(FrontRoomView v, in FrontInputs c, IReadOnlyList<OpsSiteRow> sites)
    {
        v.Pads.Clear(); v.Fleet.Clear(); v.Hostile.Clear(); v.Ghosts.Clear();
        OpsStateData ops = SupportManager.Active != null && SupportManager.Active.OpsMirror.Known ? SupportManager.Active.OpsMirror.State : null;
        Pads(v, c, sites, ops);
        QueuedCounts queued = FrontLadder.Queued(v.Row.Queue);
        v.BirdsUp = 0;
        for (int k = 0; k < Kinds.Length; k++)
        {
            bool found = TryOwn(v, k, out OrbitTrackView b), up = found && b.Alive;
            string state = FleetState(v, k, up, found && !b.Alive, b, out AvState tone);
            if (up) v.BirdsUp++;
            v.Fleet.Add(new FleetCardView
            {
                Kind = k, Bus = b.Bus, Callsign = Names[k], State = state, Tone = tone, Up = up, Fuel = up ? b.Fuel : 0f, Covers = up ? Covers(v, b) : "", Perk = PerkLine(v, k),
                CanRelocate = up && !b.Relocating && b.Geo.DeltaV >= GeoOrbit.NodeDeltaV(b.Kind, GeoOrbit.MinimumNodeChange),
                Launch = LaunchOffer(k, v.Row, queued, c),
            });
        }
        for (int i = 0; i < v.Row.Queue.Count; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            if (q.Id != ProgrammeId.LaunchSatellite || !q.HasPoint || !GeoSpace.TryUnpackLaunch(q.Kind, out BirdKind kind, out SatelliteBus bus)) continue;
            v.Ghosts.Add(new MapGhostView
            {
                U = c.Frame.U(q.X), V = c.Frame.V(q.Z), Radius = GeoSpace.Footprint(kind, bus),
                Label = "FIRST CROSSING · " + Names[(int)kind]
            });
        }
        v.BirdCap = ops != null ? ops.SatCap : 0;
        v.Asat = Offer(Front.Space, ProgrammeId.Asat, 0, v.Row, queued, c);
        for (int i = 0; ops != null && ops.Active && i < OpsWire.SlotCount; i++)
        {
            if (ops.EnemyTrackIds[i] <= 0) continue;
            int kind = (int)ops.Geo[OpsWire.SlotCount + i].Payload;
            if (kind >= Kinds.Length) continue;
            v.Hostile.Add(new HostileBirdView { Kind = kind, Id = ops.EnemyTrackIds[i], Word = GeoSpace.Names[kind] });
        }
        v.CoverageGap = "";

        for (int i = 0; v.BirdsUp > 0 && (c.SpaceLinked || c.WorldKnown) && i < v.Airbases.Count; i++)
        {
            MapAirbaseView a = v.Airbases[i];
            if (a.Side != AirbaseSide.Own || UnderOwn(v, a)) continue;
            v.CoverageGap = "GAP · " + a.Name + " NOT COVERED";
            break;
        }
    }

    internal static bool PadUp(SiteState s) => s == SiteState.Up || s == SiteState.Damaged;
    internal static bool PadBuilding(SiteState s) => s == SiteState.Building || s == SiteState.Rebuilding;

    private static void Pads(FrontRoomView v, in FrontInputs c, IReadOnlyList<OpsSiteRow> sites, OpsStateData ops)
    {
        int present = 0, down = 0, taken = 0;
        for (int i = 0; sites != null && i < sites.Count; i++)
        {
            if (sites[i].Slot >= FrontRules.PadCap) continue;
            present |= 1 << sites[i].Slot;
            if (!PadUp(sites[i].State)) down |= 1 << sites[i].Slot;
        }
        for (int i = 0; i < v.Queue.Count; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            if (q.Id != ProgrammeId.UplinkSite) continue;
            int slot = q.Slot >= 0 && q.Slot < FrontRules.PadCap && (taken & (1 << q.Slot)) == 0 ? q.Slot : FrontLadder.PadSlot(present, down, ref taken);
            if (slot < 0) continue;
            taken |= 1 << slot;
            FrontQueueView qv = v.Queue[i];
            var p = new PadView
            {
                Slot = slot, Tier = 1, Name = SiteName(slot), Building = !q.Upgrade, Upgrading = q.Upgrade, Up = q.Upgrade,
                Row = qv.Row, Progress = qv.Progress, BuildLeft = qv.BuildLeft, Links = "",
                U = q.HasPoint ? c.Frame.U(q.X) : -1f, V = q.HasPoint ? c.Frame.V(q.Z) : -1f, Place = q.HasPoint ? PlaceOf(q.X, q.Z, c) : "AUTO PLACE",
            };
            if (q.Upgrade && sites != null)
            {
                foreach (OpsSiteRow sr in sites)
                    if (sr.Slot == slot) { p.Tier = sr.Tier; p.U = c.Frame.U(sr.X); p.V = c.Frame.V(sr.Z); p.Place = PlaceOf(sr.X, sr.Z, c); break; }
            }
            v.Pads.Add(p);
            if (q.HasPoint && !q.Upgrade) v.Ghosts.Add(new MapGhostView { U = p.U, V = p.V, Label = p.Name + " · " + p.Place + " · " + (qv.Building ? FrontPanels.Clocked("", qv.BuildLeft) : Pct(qv.Progress)) });
        }
        for (int i = 0; sites != null && i < sites.Count; i++)
        {
            OpsSiteRow s = sites[i];
            if (s.Slot >= FrontRules.PadCap || (taken & (1 << s.Slot)) != 0) continue;
            bool up = PadUp(s.State), building = PadBuilding(s.State), unplaced = s.State == SiteState.Building; // a first build has no host position yet
            v.Pads.Add(new PadView { Slot = s.Slot, Tier = Math.Max((byte)1, s.Tier), Name = SiteName(s.Slot), Up = up, Building = building, Upgrading = s.Upgrading, Lost = !up && !building,
                U = unplaced ? -1f : c.Frame.U(s.X), V = unplaced ? -1f : c.Frame.V(s.Z), Place = unplaced ? "AUTO PLACE" : PlaceOf(s.X, s.Z, c), Links = "" });
        }
        v.Pads.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        v.PadsUp = 0;
        int used = ops != null ? ops.AliveMask | ops.LaunchingMask : 0;
        for (int i = 0; i < v.Pads.Count; i++)
        {
            PadView p = v.Pads[i];
            if (!p.Up) continue;
            v.PadsUp++;
            int load = 0;
            for (int s = p.Slot * SpaceProgression.MaxSatsPerPad; s < (p.Slot + 1) * SpaceProgression.MaxSatsPerPad; s++) if ((used & (1 << s)) != 0) load++;
            int cap = SpaceProgression.SatsForTier(p.Tier);
            p.Links = "LINKS " + load + "/" + cap;
            v.Pads[i] = p;
        }
    }

    private static FrontOfferView LaunchOffer(int k, FrontRow row, in QueuedCounts queued, in FrontInputs c)
    {
        // The legacy card launches STANDARD from the AUTO pad: (byte)k == PackLaunch(k, Balanced, 0).
        FrontOfferView o = Offer(Front.Space, ProgrammeId.LaunchSatellite, (byte)k, row, queued, c);
        o.Cost = SpaceProgression.Cost((BirdKind)k, SatelliteBus.Balanced, c.CostScale);
        o.BuildSeconds = (int)SpaceProgression.BuildSeconds((BirdKind)k, SatelliteBus.Balanced);
        return o;
    }

    private static string Pct(float share) => (int)(Mathf.Clamp01(share) * 100f) + " %";

    private static bool TryOwn(FrontRoomView v, int k, out OrbitTrackView b)
    {
        foreach (OrbitTrackView t in v.Birds) if (t.Own && (int)t.Kind == k) { b = t; return true; }
        b = default;
        return false;
    }

    private static string FleetState(FrontRoomView v, int k, bool up, bool lost, in OrbitTrackView b, out AvState tone)
    {
        if (up)
        {
            tone = b.Relocating ? AvState.Caution : AvState.Ready;
            return b.Relocating ? "TRANSFERRING " + FrontRules.Clock(b.EtaSeconds) : "IN ORBIT";
        }
        for (int i = 0; i < v.Queue.Count; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            if (q.Id != ProgrammeId.LaunchSatellite || !GeoSpace.TryUnpackLaunch(q.Kind, out BirdKind queuedKind, out _) || (int)queuedKind != k) continue;
            FrontQueueView qv = v.Queue[i];
            tone = !qv.Building && q.Waiting ? AvState.Caution : AvState.Info;
            return qv.Building ? FrontPanels.Clocked("LAUNCHING ", qv.BuildLeft) : q.Waiting ? "WAITS FOR A PAD" : "QUEUED · " + Pct(qv.Progress);
        }
        tone = lost ? AvState.Danger : AvState.Inert;
        return lost ? "LOST" : "NOT LAUNCHED";
    }

    private static string Covers(FrontRoomView v, in OrbitTrackView b)
    {
        string names = "";
        int n = 0;
        foreach (MapAirbaseView a in v.Airbases)
        {
            if (GeoBird.Distance(b.U, b.V, a.U, a.V) > b.Radius) continue;
            if (n++ < 3) names += (names.Length > 0 ? ", " : "") + a.Name;
        }
        return n == 0 ? "COVERS NOTHING" : "COVERS " + names + (n > 3 ? " +" + (n - 3) : "");
    }

    private static bool UnderOwn(FrontRoomView v, in MapAirbaseView a)
    {
        foreach (OrbitTrackView b in v.Birds) if (b.Own && b.Alive && GeoBird.Distance(b.U, b.V, a.U, a.V) <= b.Radius) return true;
        return false;
    }

    private static string PerkLine(FrontRoomView v, int k)
    {
        int pick = -1;
        for (int i = 0; i < v.Perks.Count; i++)
        {
            if (PerkBird(v.Perks[i].Id) != k) continue;
            if (v.Perks[i].Reason.Length == 0) { pick = i; break; }
            if (pick < 0) pick = i;
        }
        if (pick < 0) return "";
        FrontPerkView p = v.Perks[pick];
        return p.Name + (p.Reason.Length == 0 ? " READY" : p.Reason.StartsWith("NEEDS", StringComparison.Ordinal) ? " " + p.Reason : " · " + p.Reason);
    }

    private static string PlaceOf(float x, float z, in FrontInputs c)
    {
        string best = null;
        float bestD = 2f * FrontRules.PadPickMetres;
        for (int i = 0; c.Airbases != null && i < c.Airbases.Count; i++)
        {
            float d = Dist(c.Airbases[i].X, c.Airbases[i].Z, x, z);
            if (d <= bestD) { bestD = d; best = c.Airbases[i].Name; }
        }
        return best != null ? ShortName(best) : "GRID " + OpsKit.Grid(x, z);
    }

    internal static string SiteName(int slot) => "PAD-" + (Math.Min(Math.Max(slot, 0), FrontRules.PadCap - 1) + 1);

    private static void Sites(FrontRoomView v, in FrontInputs c)
    {
        SupportManager m = SupportManager.Active;
        IReadOnlyList<BoscaliSummer.Features.Support.Domain.Ops.OpsSiteRow> own = m != null ? m.OpsMirror.Sites : null;
        IReadOnlyList<CyberNodeRow> foe = m != null && m.CyberMirror.Known ? m.CyberMirror.State.Nodes : null;
        int up = 0, n = own != null ? own.Count : 0;
        for (int i = 0; i < n; i++) if (PadUp(own[i].State)) up++;
        string space = c.Family == SpaceFamilyState.Dark ? "DARK" : "DEGRADED";
        for (int i = 0; i < n; i++)
        {
            BoscaliSummer.Features.Support.Domain.Ops.OpsSiteRow s = own[i];
            if (s.State == SiteState.Building) continue; // not placed yet: no position to draw, the queue row reports the build
            bool live = PadUp(s.State), rebuilding = PadBuilding(s.State);
            v.Sites.Add(new OrbitSiteView
            {
                X = c.Frame.U(s.X), Y = c.Frame.V(s.Z), Own = true, Live = live, Rebuilding = rebuilding, Name = SiteName(s.Slot),
                State = live ? "LIVE" : rebuilding ? "REBUILDING" : "DESTROYED", Grid = "GRID " + OpsKit.Grid(s.X, s.Z),
                Cost = live ? (up <= 1 ? "LAST SITE · LOSS DARKENS SPACE" : "LOSS DEGRADES SPACE")
                    : rebuilding ? "SPACE " + space + " UNTIL REBUILT" : "SPACE " + space + " · QUEUE A LAUNCH PAD",
            });
        }
        for (int i = 0; foe != null && i < foe.Count && v.Sites.Count < 6; i++)
        {
            if (foe[i].Kind != NodeKind.Uplink) continue;
            v.Sites.Add(new OrbitSiteView
            {
                X = c.Frame.U(foe[i].X), Y = c.Frame.V(foe[i].Z), Own = false, Live = true, Name = "HOSTILE " + NodeTag(NodeKind.Uplink, foe[i].Id), State = "REVEALED",
                Grid = "GRID " + OpsKit.Grid(foe[i].X, foe[i].Z), Cost = "STRIKE IT TO DEGRADE THEIR SPACE",
            });
        }
    }
}
