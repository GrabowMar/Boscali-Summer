using System.Collections.Generic;
using System.Globalization;
using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Core.Ui.Pure;
using NuclearOption.Networking;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Features.Support.Domain.C2;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Visuals;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Presentation.Fronts;

namespace BoscaliSummer.Features.Support.Presentation;

internal enum FeedImageKind : byte { None, Optical, Sar }

internal struct FeedBracketView
{
    public int Id;
    public float U, V;
    public ProbableClass Class;
    public bool Marked, Selected;
    public string Label;
}

internal struct FeedBriefView
{
    public bool Has, Marked, FixedPoint, Moving;
    public int Id;
    public byte Percent;
    public ProbableClass Class;
    public string Title, Grid;

    public float Left;

    public float X, Z;
}

internal struct FeedStrikeView
{
    public bool Has, Held, OnPicture;
    public float Eta, Radius, U, V;
}

internal struct FeedBirdView
{
    public string State;
    public AvState Tone;
}

internal sealed class SpaceFeedView
{
    public const int MaxBrackets = 16;

    public bool Ground, ThreatActive;
    public string Threat = "";
    public FeedImageKind ImageKind;
    public Texture Image;
    public float ImageAspect = 1.6f;
    public string Refusal = "";
    public readonly List<FeedBracketView> Brackets = new List<FeedBracketView>(MaxBrackets);
    public BirdKind Source;
    public DownlinkMode Mode;

    public float Zoom = 1f;

    public bool HasLook;
    public float LookU, LookV, LookKm;

    public string LookNote = "";

    public int Link = 1, Packets, PacketsTotal = SpaceFeedRules.ResolvePackets;

    public readonly string[] Telemetry = { "", "", "", "", "" };
    public FeedStrikeView Strike;

    public Texture PostTexture;
    public string Status = "";
    public AvState StatusTone = AvState.Inert;

    public string NoContacts = "";
    public AvState NoContactsTone = AvState.Inert;
    public int SelectedId;
    public bool CanConfirm, CanSend, ConfirmFull, ZoomEnabled = true;
    public int SendCount;
    public string ConfirmHelp = "", SendHelp = "";

    public readonly FeedBirdView[] Birds = new FeedBirdView[3];
    public string ConstellationMeta = "";
    public string Words = "";
    public AvState WordsTone = AvState.Inert;

    public float ImageAge = -1f;
    public bool ImageStale;
    public FeedBriefView Brief;

    public bool Posted;
}

internal sealed partial class SpaceFeedController : MonoBehaviour, ISceneService
{
    private const float RefreshFull = 0.08f, RequestTimeout = 6f, WordsHold = 10f;
    private const float OpticalWidth = 640f, OpticalHeight = 400f;

    private const float StrikeHold = 8f;

    private SupportManager manager;
    private CallsController calls;
    private SupportSettings settings;

    private readonly FeedDraft draft = new FeedDraft();
    private readonly SpaceFeedView view = new SpaceFeedView();
    private readonly List<FeedEntry> entries = new List<FeedEntry>(SpaceWire.MaxContacts + SpaceWire.MaxMarks);
    private readonly int[] sendIds = new int[SpaceCommand.MaxIds];

    private bool visible, leaseOpen, dirty;

    internal float WatchUntil { get; set; }
    internal bool ReportWatch { get; set; }
    private float nextRefresh, nextActivity, failedUntil;
    private int lastFaction;

    private SatelliteImager imager;
    private SarCollector sar;
    private DownlinkPost post;
    private readonly Vector2[] glowUv = new Vector2[DownlinkPost.MaxGlows];
    private int sarSerial, radarBaseline, cameraBaseline;
    private float sarCaptureAt = -1f;
    private GlobalPosition sarTarget;
    private bool baselined;

    private string aimNote = "";

    private int acquireKey;
    private float acquireAt;

    private int markRequest, sendRequest, markTrack;
    private float markAt, sendAt;

    private int chainTrack;
    private bool chainSingle;
    private float chainAt;

    private const float StaleLookSeconds = 60f, PostedHold = 20f;
    private int cameraSeen, radarSeen;
    private float cameraAt = -1f, radarAt = -1f, postedAt = -100f;
    private int briefId;
    private float briefX, briefZ;
    private string briefGrid = "";
    private string feedWords = "";
    private AvState feedTone = AvState.Inert;
    private float feedWordsAt = -100f;

    internal SpaceFeedView View => view;

    public void Configure(SupportManager manager, CallsController calls, SupportSettings settings)
    {
        this.manager = manager;
        this.calls = calls;
        this.settings = settings;
        if (manager != null) manager.SpaceReplied += OnReply;
    }

    internal bool Shown => visible;

    internal void SetVisible(bool on)
    {
        if (visible == on) return;
        visible = on;
        float now = SupportManager.MissionNow();
        if (on) { if (!draft.CanRestore(now)) draft.Clear(); draft.Touch(now); }
        else
        {
            draft.Close(now);
            if (imager != null) imager.Visible = false;
            if (sar != null) sar.Visible = false;
            post?.SetVisible(false);
        }
        if (on && post != null) post.SetVisible(true);
        dirty = true;
    }

    public void ResetForScene()
    {
        ClearView();
        leaseOpen = false;
        visible = false;
        WatchUntil = 0f;
        ReportWatch = false;
        baselined = false;
        SpaceCockpitThreatProbe.ResetForScene();
        DisposeSensors();
    }

    private void OnDestroy()
    {
        if (manager != null) manager.SpaceReplied -= OnReply;
        DisposeSensors();
        SpaceCockpitThreatProbe.ResetForScene();
    }

    private void DisposeSensors()
    {
        if (imager != null) Destroy(imager.gameObject);
        imager = null;
        post?.Dispose();
        post = null;
        sar?.Dispose();
        sar = null;
        sarSerial = 0;
        sarCaptureAt = -1f;
    }

    private void ClearView()
    {
        draft.Clear();
        entries.Clear();
        markRequest = sendRequest = chainTrack = 0;
        feedWords = "";
        feedWordsAt = -100f;
        cameraAt = radarAt = -1f;
        postedAt = -100f;
        view.Brief = default;
        view.Brackets.Clear();
        view.Image = null;
        view.PostTexture = null;
        view.HasLook = false;
        view.Strike = default;
        view.ImageKind = FeedImageKind.None;
        sar?.Dispose();
        sar = null;
        sarSerial = 0;
        sarCaptureAt = -1f;
        cameraBaseline = cameraSeen = manager != null ? manager.CameraSerial : 0;
        radarBaseline = radarSeen = manager != null ? manager.RadarScanSerial : 0;
        if (imager != null) imager.SetApprovedContacts(null);
        dirty = true;
    }

    private void Update()
    {
        if (manager == null) return;
        float now = SupportManager.MissionNow();
        if (!baselined && SpaceRules.MissionTime(now))
        {
            baselined = true;
            radarBaseline = radarSeen = manager.RadarScanSerial;
            cameraBaseline = cameraSeen = manager.CameraSerial;
        }
        WatchFaction();
        ExpireRequests(now);
        AdvanceChain(now);
        WatchEvents(now);

        bool wanted = visible || ReportWatch || Time.unscaledTime < WatchUntil;
        leaseOpen = manager.SpaceFeedWanted;
        if (wanted && !leaseOpen) { manager.SpaceOpenFeed(); leaseOpen = true; }
        else if (!wanted && leaseOpen)
        {
            manager.SpaceCloseFeed();
            leaseOpen = false;
            if (imager != null) imager.Visible = false;
            if (sar != null) sar.Visible = false;
        }
        if (!visible) return;

        float wall = Time.unscaledTime;
        if (wall < failedUntil) return;
        if (!dirty && wall < nextRefresh)
        {
            try { sar?.Tick(now); }
            catch (Exception e) { FailFeed(e, wall); }
            return;
        }
        nextRefresh = wall + RefreshFull;
        dirty = false;
        try { Refresh(now); }
        catch (Exception e) { FailFeed(e, wall); }
    }

    private void FailFeed(Exception e, float wall)
    {
        failedUntil = wall + 2f;
        Plugin.Logger?.LogError("SPACE feed refresh failed: " + e);
        dirty = true;
    }

    private void WatchFaction()
    {
        int key = 0;
        if (GameManager.GetLocalPlayer(out Player player) && player != null && player.HQ != null) key = manager.FactionKeyOf(player.HQ);
        if (key == lastFaction) return;
        bool switched = lastFaction != 0;
        lastFaction = key;
        if (!switched) return;
        ClearView();
    }

    private void ExpireRequests(float now)
    {
        if (markRequest != 0 && now - markAt > RequestTimeout) { markRequest = chainTrack = 0; Say("NEGATIVE: NO ANSWER — MARK AGAIN", AvState.Danger, AvUiCue.Caution); }
        if (sendRequest != 0 && now - sendAt > RequestTimeout) { sendRequest = 0; Say("NEGATIVE: NO ANSWER — CHECK THE BOARD", AvState.Danger, AvUiCue.Caution); }
    }

    private void WatchEvents(float now)
    {
        if (!baselined) return;
        if (manager.CameraSerial != cameraSeen)
        {
            cameraSeen = manager.CameraSerial; cameraAt = now;
            dirty = true;
        }
        if (manager.RadarScanSerial != radarSeen)
        {
            radarSeen = manager.RadarScanSerial; radarAt = now;
            dirty = true;
        }
    }

    private void Refresh(float now)
    {
        SpaceFeedMirror mirror = manager.SpaceMirror;
        SpaceFeedState state = mirror.State;
        bool known = mirror.Known;

        SpaceFeedEntries.Build(state.Contacts, state.Marks, now, entries);

        if (draft.Selected != 0 && known && state.Feed && IndexOf(draft.Selected) < 0) draft.Selected = 0;
        view.SelectedId = draft.Selected;
        view.Source = draft.Source;
        view.Mode = draft.Mode;
        view.Zoom = draft.Zoom;
        view.ZoomEnabled = draft.Source != BirdKind.Radar;

        view.Link = SpaceFeedRules.LinkQuality(state.UplinksLive, state.UplinksTotal, false);
        Acquire(Time.unscaledTime);

        FillThreat();
        FillBirds(state, known, now);
        FillImage(state, known, now);
        view.ImageAge = -1f;
        view.ImageStale = false;
        float lookAt = draft.Source == BirdKind.Radar ? sarCaptureAt : draft.Source == BirdKind.Optical ? cameraAt : -1f;
        if (view.LookNote == "BOOKED COLLECTION" && TryCollectedLook(draft.Source, now, out _, out float capturedAt))
            lookAt = capturedAt;
        if (view.ImageKind != FeedImageKind.None && lookAt >= 0f)
        {
            view.ImageAge = Math.Max(0f, now - lookAt);
            view.ImageStale = view.ImageAge > StaleLookSeconds;
        }
        view.Status = StatusFor(state, known);
        if (view.Strike.Held) view.Status += " · HOLD · IMPACT";
        view.StatusTone = !known || !state.Active || state.Family == SpaceFamilyState.Dark ? AvState.Danger
            : state.Family == SpaceFamilyState.Degraded ? AvState.Caution : AvState.Info;
        FillBrief(now);
        FillNoContacts(state, known, now);
        FillActions(state, known);
        FillWords(now);
    }

    private int IndexOf(int id)
    {
        for (int i = 0; i < entries.Count; i++) if (entries[i].Id == id) return i;
        return -1;
    }

    private void FillThreat()
    {
        if (!SpaceCockpitThreatProbe.TryRead(out CockpitThreatSnapshot snap)) snap = default;
        view.Ground = !snap.ValidOwnship;
        string strip = SpaceFeedRules.ThreatStrip(snap);
        view.ThreatActive = strip.Length > 0;
        view.Threat = view.ThreatActive ? "WARNING · " + strip
            : snap.ValidOwnship ? "NO CRITICAL WARNING" : "GROUND OPERATOR · NO COCKPIT WARNINGS";
    }

    private void FillBirds(SpaceFeedState state, bool known, float now)
    {
        bool linked = known && state.Active;
        bool haveLocal = GameManager.GetLocalPlayer(out Player player) && player != null;
        int radarSeconds = SpaceFeedRules.RadarReadySeconds(state.RadarReadyAt, now);
        bool radarUnavailable = state.RadarReadyAt == SpaceWire.RadarUnavailable;
        for (int i = 0; i < view.Birds.Length; i++)
        {
            var bird = (BirdKind)i;
            bool has = linked && haveLocal && manager.HasSpaceBird(player.HQ, bird);
            string word = C2Orbit.BirdState(bird, linked, has, state.Family, radarSeconds, radarUnavailable, out C2Tone tone);
            view.Birds[i] = new FeedBirdView { State = word, Tone = C2Kit.StateOf(tone) };
        }
        view.ConstellationMeta = C2Orbit.ConstellationMeta(known, state.Active, state.UplinksLive, state.Family);
    }

    private string StatusFor(SpaceFeedState state, bool known)
    {
        string line = SpaceFeedRules.StatusLine(state, known);
        if (draft.Source == BirdKind.Radar && sar != null && sar.Phase != SarPhase.Idle && sar.Phase != SarPhase.Complete)
            line += sar.Phase == SarPhase.Collecting ? " · SAR COLLECTING " + Mathf.RoundToInt(sar.Progress * 100f) + "%" : " · SAR PROCESSING";
        return line;
    }

    private void FillImage(SpaceFeedState state, bool known, float now)
    {
        view.ImageKind = FeedImageKind.None;
        view.Image = null;
        view.PostTexture = null;
        view.Refusal = "";
        view.HasLook = false;
        view.LookNote = "";
        view.Strike = default;
        view.Brackets.Clear();
        for (int i = 0; i < view.Telemetry.Length; i++) view.Telemetry[i] = "";
        if (imager != null) imager.Visible = false;
        if (sar != null) sar.Visible = false;

        if (!known || !state.Active) { view.Refusal = "NEGATIVE: NO SPACE LINK — BUILD A LAUNCH PAD"; return; }
        if (state.Family == SpaceFamilyState.Dark) { view.Refusal = "NEGATIVE: SPACE OFFLINE — BUILD A LAUNCH PAD"; return; }
        if (!GameManager.GetLocalPlayer(out Player player) || player == null || !manager.HasSpaceBird(player.HQ, draft.Source))
        {
            view.Refusal = "NEGATIVE: NO " + GeoSpace.Names[(int)draft.Source] + " SATELLITE — LAUNCH ONE ON SATELLITES";
            return;
        }
        if (draft.Source == BirdKind.Radar) FillRadar(state, now);
        else FillOptical(state, now, player.HQ);
    }

    private bool TryCollectedLook(BirdKind bird, float now, out GlobalPosition aim, out float capturedAt)
    {
        aim = default;
        capturedAt = -1f;
        var ops = manager.OpsMirror;
        if ((int)bird >= OrbitCollection.SensorCount || !ops.Known || !ops.State.Active || ops.State.Faction != lastFaction) return false;
        int slot = ops.State.KindSlot(bird, now);
        if (slot < 0) return false;
        OrbitCollection collection = ops.State.Slots[slot].Pass;
        if (collection.Status != OrbitCollection.Collected || now - collection.At >= OrbitCollection.RetainSeconds) return false;
        Fronts.MapFrame frame = Fronts.FrontController.Frame();
        aim = new GlobalPosition(frame.X(collection.U), 0f, frame.Z(collection.V));
        capturedAt = collection.At;
        return true;
    }

    private bool TryAim(BirdKind bird, SpaceFeedState state, FactionHQ hq, float now, out GlobalPosition aim, out float captureAt)
    {
        bool collected = TryCollectedLook(bird, now, out GlobalPosition collectedAt, out float collectionTime) && collectionTime >= cameraAt;
        captureAt = collected ? collectionTime : cameraAt >= 0f ? cameraAt : now;
        int index = IndexOf(draft.Selected);

        if (draft.Zoom > 1.01f && bird == BirdKind.Optical && index >= 0) { aim = new GlobalPosition(entries[index].X, 0f, entries[index].Z); return true; }
        if (collected) { aim = collectedAt; aimNote = "BOOKED COLLECTION"; return true; }
        if (bird == BirdKind.Optical && manager.CameraSerial > cameraBaseline && now - cameraAt < StaleLookSeconds) { aim = manager.CameraTarget; return true; }
        if (bird == BirdKind.Radar && manager.RadarScanSerial > radarBaseline) { aim = manager.RadarScanTarget; return true; }

        float x = 0f, z = 0f;
        int n = 0;
        for (int i = 0; i < state.Contacts.Count; i++)
        {
            if (state.Contacts[i].Source != bird) continue;
            x += state.Contacts[i].X; z += state.Contacts[i].Z; n++;
        }
        if (n > 0) { aim = new GlobalPosition(x / n, 0f, z / n); return true; }
        return TryDefaultLook(bird, hq, now, out aim);
    }

    private const float DefaultLookMove = 500f;
    private BirdKind lookBird;
    private SatelliteBus lookBus;
    private float lookKeyX = float.NaN, lookKeyZ, lookX, lookZ;
    private int lookKind;
    private readonly float[] airX = new float[32], airZ = new float[32];
    private static readonly Func<float, float, bool> IsLand = Land;

    private bool TryDefaultLook(BirdKind bird, FactionHQ hq, float now, out GlobalPosition aim)
    {
        aim = default;
        if (hq == null || !manager.TryOwnGeo(hq, (int)bird, out GeoBird geo)) return false;
        Fronts.MapFrame frame = Fronts.FrontController.Frame();
        var nadir = new GlobalPosition(frame.X(geo.U(now)), 0f, frame.Z(geo.V(now)));
        if (!geo.NextTheatrePass(now, out OrbitPass pass) || !pass.Contains(now)) return false;
        if (bird != lookBird || geo.Bus != lookBus || !(Mathf.Abs(nadir.x - lookKeyX) <= DefaultLookMove && Mathf.Abs(nadir.z - lookKeyZ) <= DefaultLookMove))
        {
            lookBird = bird; lookBus = geo.Bus; lookKeyX = nadir.x; lookKeyZ = nadir.z;
            int n = 0;
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                {
                    if (n >= airX.Length || a == null || a.AttachedAirbase || a.UnitDestroyed()) continue;
                    GlobalPosition p = (a.center != null ? a.center : a.transform).GlobalPosition();
                    airX[n] = p.x; airZ[n] = p.z; n++;
                }
            float radius = GeoSpace.Footprint(bird, geo.Bus) * frame.W;
            (lookX, lookZ, lookKind) = SpaceFeedRules.DefaultLook(nadir.x, nadir.z, radius, airX, airZ, n, IsLand);
        }
        aimNote = lookKind == SpaceFeedRules.LookAirbase ? "NEAREST AIRBASE" : lookKind == SpaceFeedRules.LookLand ? "NEAREST LAND"
            : lookKind == SpaceFeedRules.LookWater ? "NADIR · OPEN WATER" : "NADIR";
        aim = new GlobalPosition(lookX, 0f, lookZ);
        return true;
    }

    private static bool Land(float x, float z)
    {
        Vector3 local = new GlobalPosition(x, 0f, z).ToLocalPosition();
        var origin = new Vector3(local.x, Datum.LocalSeaY + 8000f, local.z);
        return Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 16000f, (int)PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY + 1f;
    }

    private bool TryStrike(float now, out ActiveStrikeInfo strike)
    {
        strike = default;
        bool found = false;
        IReadOnlyList<ActiveStrikeInfo> list = manager.ActiveStrikes;
        for (int i = 0; i < list.Count; i++)
        {
            ActiveStrikeInfo s = list[i];
            if ((s.ActionId != SupportActionId.Artillery && s.ActionId != SupportActionId.Starfall) || now >= s.ImpactTime + StrikeHold) continue;
            if (!found || s.StartTime >= strike.StartTime) { strike = s; found = true; }
        }
        return found;
    }

    private void FillOptical(SpaceFeedState state, float now, FactionHQ hq)
    {
        bool strikeView = draft.Mode == DownlinkMode.Strike;
        bool haveStrike = TryStrike(now, out ActiveStrikeInfo strike);
        GlobalPosition aim;
        bool aimed;
        aimNote = "";
        float captureAt = now;
        if (!strikeView) aimed = TryAim(BirdKind.Optical, state, hq, now, out aim, out captureAt);
        else if (haveStrike) { aim = strike.Target; aimed = true; }
        else aimed = TryDefaultLook(BirdKind.Kinetic, hq, now, out aim);
        view.LookNote = aimNote;
        if (!aimed)
        {
            view.Refusal = "NO CAMERA PRODUCT · BOOK A PASS IN FLEET";
            return;
        }
        EnsureImager();
        if (imager == null || !imager.Ready) { view.Refusal = "NEGATIVE: CAMERA UNAVAILABLE — VIDEO MEMORY BUDGET FULL"; return; }
        bool haveSky = SpaceSky.TrySample(aim, out WeatherViewSample sky);
        DownlinkMode look = draft.Mode == DownlinkMode.Ir || draft.Mode == DownlinkMode.LowLight ? draft.Mode
            : strikeView && haveSky && sky.Night ? DownlinkMode.Ir : DownlinkMode.Eo;
        imager.NightCapable = look != DownlinkMode.Eo;
        imager.SetSky(haveSky, sky);
        if (imager.Output == null)
        {
            view.Refusal = imager.Verdict == OpticalVerdict.NightUnavailable ? "NEGATIVE: EO HAS NO PICTURE AT NIGHT — SWITCH TO IR OR LOW LIGHT" : imager.Words;
            return;
        }
        float radius = SpaceFeedRules.OpticalRadius(settings.OpticalSceneRadius.Value, sky);
        float footprint = SpaceFeedRules.Footprint(draft.Zoom, radius);
        bool stare = !strikeView && draft.Zoom > 1.01f && IndexOf(draft.Selected) >= 0;
        (draft.PanX, draft.PanZ) = SpaceFeedRules.ClampPan(draft.PanX, draft.PanZ, stare ? 0f : SpaceFeedRules.PanReach(draft.Zoom, radius));
        var lookAt = new GlobalPosition(aim.x + draft.PanX, 0f, aim.z + draft.PanZ);
        Vector3 aimLocal = lookAt.ToLocalPosition();
        if (SupportTargeting.TryMapPoint(lookAt, out Vector3 ground)) aimLocal = ground;
        BirdKind bird = strikeView ? BirdKind.Kinetic : BirdKind.Optical;
        imager.Visible = true;
        imager.SetApprovedContacts(state.Contacts);
        Vector3 los = SatelliteSky.LineOfSight(bird, lookAt, captureAt);
        imager.Aim(aimLocal, los, Vector3.forward, footprint, 8f);
        Look(lookAt, footprint);
        FillTelemetry(bird, los, footprint, haveSky, sky);
        view.ImageKind = FeedImageKind.Optical;
        view.ImageAspect = OpticalWidth / OpticalHeight;
        IReadOnlyList<OpticalBracket> found = imager.Brackets;
        int glows = 0;
        for (int i = 0; i < found.Count && view.Brackets.Count < SpaceFeedView.MaxBrackets; i++)
        {
            view.Brackets.Add(new FeedBracketView
            {
                Id = found[i].Id, U = found[i].Uv.x, V = found[i].Uv.y, Class = found[i].Class, Label = Tagged(found[i].Id, found[i].Label),
                Marked = MarkedId(found[i].Id), Selected = found[i].Id == draft.Selected
            });
            glowUv[glows++] = found[i].Uv;
        }
        if (haveStrike)
        {
            Vector3 impact = strike.Target.ToLocalPosition();
            if (SupportTargeting.TryMapPoint(strike.Target, out Vector3 impactGround)) impact = impactGround;
            bool onPicture = imager.TryProject(impact, out Vector2 uv);
            bool held = now >= strike.ImpactTime;
            if (strikeView) view.Strike = new FeedStrikeView { Has = true, Held = held, OnPicture = onPicture, Eta = Math.Max(0f, strike.ImpactTime - now), Radius = strike.Radius, U = uv.x, V = uv.y };
            if (held && onPicture && glows < glowUv.Length) glowUv[glows++] = uv;
        }
        if (look == DownlinkMode.Eo) { view.Image = imager.Output; return; }
        if (post == null) post = new DownlinkPost();
        Texture picture = post.Process(imager.Output, look, SpaceFeedRules.ResolveBands(view.Link), view.Packets / (float)SpaceFeedRules.ResolvePackets, glowUv, glows);
        if (picture == null)
        {
            view.Refusal = post.Words.Length > 0 ? post.Words : SpaceFeedRules.ModeWord(look) + " PROCESSING — STAND BY";
            view.Brackets.Clear();
            return;
        }
        view.Image = view.PostTexture = picture;
    }

    private void Look(GlobalPosition at, float widthMetres)
    {
        Fronts.MapFrame frame = Fronts.FrontController.Frame();
        view.HasLook = true;
        view.LookU = frame.U(at.x);
        view.LookV = frame.V(at.z);
        view.LookKm = widthMetres / 1000f;
    }

    private void FillTelemetry(BirdKind bird, Vector3 los, float footprint, bool haveSky, in WeatherViewSample sky)
    {
        bool sar = bird == BirdKind.Radar;
        float elevation = Mathf.Asin(Mathf.Clamp(los.y, -1f, 1f));
        float slantKm = GeoOrbit.AltitudeKm(bird) / Mathf.Max(0.2f, Mathf.Sin(elevation));
        string[] t = view.Telemetry;
        t[0] = sar ? "RES 1.0 M" : "GSD " + (footprint / OpticalWidth).ToString("0.00", CultureInfo.InvariantCulture) + " M";
        t[1] = "SLANT " + Mathf.RoundToInt(slantKm).ToString(CultureInfo.InvariantCulture) + " KM";
        t[2] = "ELEV " + Mathf.RoundToInt(elevation * Mathf.Rad2Deg) + "°";
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null && level.sun != null ? level.sun : RenderSettings.sun;
        if (sun != null)
        {
            Vector3 f = sun.transform.forward;
            float height = Mathf.Asin(Mathf.Clamp(-f.y, -1f, 1f)) * Mathf.Rad2Deg;
            t[3] = height <= 0f ? "SUN DOWN" : "SUN " + Mathf.RoundToInt(height) + "° · SHADOW " + Scalar.Point8(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
        }
        if (sar) { t[4] = "ALL WEATHER"; return; }
        if (!haveSky) { t[4] = "SKY UNKNOWN"; return; }
        float cover = SpaceFeedRules.Softness(sky);
        t[4] = (cover < 0.15f ? "CLEAR" : cover < 0.45f ? "SCATTERED" : cover < 0.8f ? "BROKEN" : "OVERCAST") + (sky.Rain01 > 0.2f ? " · RAIN" : "") + (sky.Night ? " · NIGHT" : "");
    }

    private void FillRadar(SpaceFeedState state, float now)
    {
        if (TryCollectedLook(BirdKind.Radar, now, out GlobalPosition target, out float captureAt) && captureAt > sarCaptureAt && captureAt >= radarAt)
            BeginSar(target, BitConverter.SingleToInt32Bits(captureAt), now, captureAt);
        else if (manager.RadarScanSerial > radarBaseline && manager.RadarScanSerial != sarSerial && radarAt > sarCaptureAt)
            BeginSar(manager.RadarScanTarget, manager.RadarScanSerial, now, radarAt);
        if (sar == null || sar.Phase == SarPhase.Idle)
        {
            view.Refusal = "NO RADAR PRODUCT · BOOK A PASS IN FLEET";
            return;
        }
        sar.Visible = true;
        for (int i = 0; i < state.Contacts.Count; i++)
            if (state.Contacts[i].Source == BirdKind.Radar) sar.AddApprovedContact(state.Contacts[i]);
        sar.Tick(now);
        if (sar.Image == null) { view.Refusal = "NEGATIVE: RADAR PRODUCT UNAVAILABLE — FIRE RECON PASS AGAIN"; return; }
        view.ImageKind = FeedImageKind.Sar;
        if (sarCaptureAt != radarAt) view.LookNote = "BOOKED COLLECTION";
        view.Image = sar.Image;
        view.ImageAspect = SarCollector.ImageWidth / (float)SarCollector.ImageHeight;
        Look(sarTarget, 2f * settings.SarSceneRadius.Value);
        FillTelemetry(BirdKind.Radar, SatelliteSky.LineOfSight(BirdKind.Radar, sarTarget, sarCaptureAt), 0f, false, default);
        if (sar.Phase == SarPhase.Complete)
            for (int i = 0; i < state.Contacts.Count && view.Brackets.Count < SpaceFeedView.MaxBrackets; i++)
            {
                FeedContact c = state.Contacts[i];
                if (c.Source != BirdKind.Radar || c.Expires <= now || !sar.TryProject(c, out Vector2 uv)) continue;
                view.Brackets.Add(new FeedBracketView
                {
                    Id = c.Id, U = uv.x, V = uv.y, Class = c.Class, Label = Tagged(c.Id, SpaceFeedRules.ContactLabel(c.Class, c.Percent)),
                    Marked = MarkedId(c.Id), Selected = c.Id == draft.Selected
                });
            }
    }

    private void BeginSar(GlobalPosition target, int serial, float now, float capturedAt)
    {
        if (sar == null) sar = new SarCollector();
        Vector3 los = SatelliteSky.LineOfSight(BirdKind.Radar, target, capturedAt);
        double horizontal = Math.Sqrt((double)los.x * los.x + (double)los.z * los.z);
        double elevation = Math.Atan2(los.y, horizontal);
        double azX = horizontal > 1e-6 ? los.x / horizontal : 0.0, azZ = horizontal > 1e-6 ? los.z / horizontal : 1.0;
        double altitude = 1000 * GeoOrbit.AltitudeKm(BirdKind.Radar);
        double slant = altitude / Math.Max(0.2, Math.Sin(elevation));
        sar.Begin(target, Math.PI * 0.5 - elevation, azX, azZ, slant, altitude,
            settings.SarSceneRadius.Value, serial, now);
        sarSerial = serial;
        sarCaptureAt = capturedAt;
        sarTarget = target;
    }

    private void Acquire(float wall)
    {
        float now = SupportManager.MissionNow();
        int pick = draft.Source == BirdKind.Radar ? manager.RadarScanSerial : draft.Source == BirdKind.Optical ? manager.CameraSerial
            : TryStrike(now, out ActiveStrikeInfo s) ? s.RequestId : 0;
        int key = unchecked(((int)draft.Mode * 397 + draft.Selected) * 397 + pick);
        if (key != acquireKey) { acquireKey = key; acquireAt = wall; draft.PanX = draft.PanZ = 0f; }
        float t = Mathf.Clamp01((wall - acquireAt) / SpaceFeedRules.ResolveSeconds(view.Link));
        view.Packets = Mathf.RoundToInt(t * SpaceFeedRules.ResolvePackets);
    }

    private void AdvanceChain(float now)
    {
        if (chainTrack == 0 || markRequest != 0) return;
        if (MarkedId(chainTrack)) { int lead = chainTrack; chainTrack = 0; SendMarks(lead, chainSingle); return; }
        if (now - chainAt > RequestTimeout * 2f) { chainTrack = 0; Say("NEGATIVE: MARK NOT ON THE BOARD — PRESS SEND AGAIN", AvState.Danger, AvUiCue.Caution); }
    }

    private void EnsureImager()
    {
        if (imager != null || Application.isBatchMode) return;
        imager = SatelliteImager.Create((int)OpticalWidth, (int)OpticalHeight);
    }

    private string Tagged(int id, string label) => id == draft.Selected ? C2Orbit.TrackId(id) + " " + label : label;

    private bool MarkedId(int id)
    {
        var marks = manager.SpaceMirror.State.Marks;
        for (int i = 0; i < marks.Count; i++) if (marks[i].Id == id) return true;
        return false;
    }

    private void FillBrief(float now)
    {
        int index = IndexOf(draft.Selected);
        if (index < 0) { view.Brief = default; return; }
        FeedEntry e = entries[index];
        if (briefId != e.Id || briefX != e.X || briefZ != e.Z) { briefId = e.Id; briefX = e.X; briefZ = e.Z; briefGrid = OpsKit.Grid(e.X, e.Z); }
        view.Brief = new FeedBriefView
        {
            Has = true, Id = e.Id, Class = e.Class, Percent = e.Percent, Moving = e.Moving, Marked = e.Marked, FixedPoint = e.Kind == FeedEntryKind.Mark,
            Title = SpaceFeedEntries.Title(e), Grid = briefGrid, Left = e.Expires - now, X = e.X, Z = e.Z
        };
    }

    private void FillNoContacts(SpaceFeedState state, bool known, float now)
    {
        view.NoContacts = "";
        view.NoContactsTone = AvState.Inert;
        if (!known || !state.Active || !state.Feed || entries.Count > 0) return;
        int seconds = SpaceFeedRules.RadarReadySeconds(state.RadarReadyAt, now);
        bool unavailable = state.RadarReadyAt == SpaceWire.RadarUnavailable;
        view.NoContacts = SpaceFeedRules.NoContactsLine(state.Family, state.UplinksLive, seconds, unavailable);
        view.NoContactsTone = state.Family == SpaceFamilyState.Dark || state.UplinksLive <= 0 ? AvState.Danger
            : unavailable ? AvState.Caution : seconds <= 0 ? AvState.Ready : AvState.Caution;
    }

    private void FillActions(SpaceFeedState state, bool known)
    {
        bool linked = known && state.Active && state.Family != SpaceFamilyState.Dark;
        int index = IndexOf(draft.Selected);
        bool confirmable = linked && index >= 0 && SpaceFeedEntries.CanConfirm(entries[index]) && markRequest == 0;
        view.ConfirmFull = confirmable && state.LiveMarks >= SpaceWire.MaxMarks;
        view.CanConfirm = confirmable && !view.ConfirmFull;
        view.ConfirmHelp = view.ConfirmFull ? "12 of 12 MARKs held: TRANSMIT them or wait for one to expire."
            : index < 0 ? "Select a contact bracket or target first."
            : !SpaceFeedEntries.CanConfirm(entries[index]) ? "This target is already MARKed, or is a fixed MARK point."
            : "MARK the selected target. The host answers CONFIRMED, NEUTRAL, DECOY or FRIENDLY; only CONFIRMED can be posted.";
        view.SendCount = linked ? Math.Min(SpaceCommand.MaxIds, state.Marks.Count) : 0;
        view.CanSend = linked && state.Marks.Count > 0 && sendRequest == 0;
        view.SendHelp = state.Marks.Count == 0 ? "No live MARKs: CONFIRM a target first."
            : "Post your live MARKs as one strike package on MIS JOBS. The first pilot to claim it fires.";
    }

    private void FillWords(float now)
    {
        string words; AvState tone;
        view.Posted = now - postedAt < PostedHold;
        float callAt = calls != null ? calls.LastWordsAt : -100f;
        bool callRecent = calls != null && calls.LastWords.Length > 0 && now - callAt < WordsHold;
        bool feedRecent = feedWords.Length > 0 && now - feedWordsAt < WordsHold;
        if (callRecent && (!feedRecent || callAt >= feedWordsAt)) { words = calls.LastWords; tone = ToneOf(words); }
        else if (feedRecent) { words = feedWords; tone = feedTone; }
        else if (calls != null && calls.Armed != null) { words = "ARMED CALL · PRESS ITS CALL AGAIN, OR RIGHT-CLICK THE MAP"; tone = AvState.Caution; }
        else if (IntentWords.IsKnown(manager.SpaceMirror.State.Intent)) { words = manager.SpaceMirror.State.Intent; tone = AvState.Info; }
        else { words = view.Ground ? "READY · CLICK A TARGET, CONFIRM, THEN TRANSMIT" : "READY · FLY ON: KEYBOARD AND JOYSTICK STAY LIVE"; tone = AvState.Ready; }
        view.Words = words;
        view.WordsTone = tone;
    }

    private static AvState ToneOf(string words) =>
        words.StartsWith("NEGATIVE", StringComparison.Ordinal) ? AvState.Danger
        : words.StartsWith("SHOT", StringComparison.Ordinal) || words.StartsWith("MARK CONFIRMED", StringComparison.Ordinal) ? AvState.Ready
        : words.StartsWith("ARMED", StringComparison.Ordinal) ? AvState.Caution : AvState.Info;

    private void Say(string words, AvState tone, AvUiCue cue)
    {
        feedWords = words ?? "";
        feedTone = tone;
        feedWordsAt = SupportManager.MissionNow();
        AvUiSound.Play(cue);
        dirty = true;
    }

    public void Touch()
    {
        draft.Touch(SupportManager.MissionNow());

        if (manager != null && Time.unscaledTime >= nextActivity) { nextActivity = Time.unscaledTime + 2f; manager.SpaceFeedActivity(); }
    }

    public void SelectEntry(int id)
    {
        draft.Selected = IndexOf(id) >= 0 ? id : 0;
        dirty = true;
    }

    public void SetSource(BirdKind source)
    {
        if (source == draft.Source) { Changed(); return; }
        SetMode(source == BirdKind.Radar ? DownlinkMode.Sar : source == BirdKind.Kinetic ? DownlinkMode.Strike : DownlinkMode.Eo);
    }

    public void SetMode(DownlinkMode mode)
    {
        if (mode > DownlinkMode.Strike) return;
        draft.Mode = mode;
        Changed();
    }

    private void Changed()
    {
        if (!visible)
        {
            float now = SupportManager.MissionNow();
            if (!draft.CanRestore(now)) { DownlinkMode mode = draft.Mode; draft.Clear(); draft.Mode = mode; }
            draft.Close(now);
        }
        dirty = true;
    }

    public void CycleZoom() => SetZoom(SpaceFeedRules.NextZoomStep(draft.Zoom));

    public void SetZoom(float zoom) { draft.Zoom = SpaceFeedRules.ClampZoom(zoom); dirty = true; }

    public void Pan(float dx, float dz)
    {
        if (!float.IsFinite(dx) || !float.IsFinite(dz)) return;
        draft.PanX += dx; draft.PanZ += dz;
        dirty = true;
    }

    public void ResetLook() { draft.PanX = draft.PanZ = 0f; dirty = true; }

    public void SendToTasked()
    {
        if (manager == null || chainTrack != 0 || markRequest != 0 || sendRequest != 0) return;
        int index = IndexOf(draft.Selected);
        if (index >= 0 && SpaceFeedEntries.CanConfirm(entries[index]))
        {
            Confirm();
            if (markRequest != 0) { chainTrack = markTrack; chainSingle = false; chainAt = SupportManager.MissionNow(); }
            return;
        }
        if (manager.SpaceMirror.State.Marks.Count == 0) { Say("NEGATIVE: NOTHING TO TRANSMIT — SELECT A TARGET", AvState.Danger, AvUiCue.Caution); return; }
        Send();
    }

    public void Confirm()
    {
        int index = IndexOf(draft.Selected);
        if (manager == null || index < 0 || !SpaceFeedEntries.CanConfirm(entries[index]) || markRequest != 0) return;
        RequestMark(entries[index].Id);
    }

    private void RequestMark(int track)
    {
        if (manager.SpaceMirror.State.LiveMarks >= SpaceWire.MaxMarks) { Say("NEGATIVE: 12 OF 12 MARKS HELD — TRANSMIT OR WAIT", AvState.Danger, AvUiCue.Caution); return; }
        int id = manager.SpaceMark(track);
        if (id <= 0) { Say("NEGATIVE: NO HOST LINK — WAIT FOR THE LINK, THEN PRESS AGAIN", AvState.Danger, AvUiCue.Caution); return; }
        markRequest = id;
        markTrack = track;
        markAt = SupportManager.MissionNow();
        Say("MARK SENT — STAND BY FOR THE HOST", AvState.Info, AvUiCue.Press);
    }

    public void Send() => SendMarks(draft.Selected);

    private bool SendMarks(int lead, bool single = false)
    {
        if (manager == null || sendRequest != 0) return false;
        var marks = manager.SpaceMirror.State.Marks;
        int id;
        if (single)
        {
            if (!MarkedId(lead)) return false;
            id = manager.SpaceSendOrbitalIntel(lead);
        }
        else
        {
            int n = SpaceFeedEntries.SendIds(marks, lead, sendIds);
            if (n == 0) return false;
            var ids = new int[n];
            Array.Copy(sendIds, ids, n);
            id = manager.SpaceSend(ids);
        }
        if (id <= 0) { Say("NEGATIVE: NO HOST LINK — WAIT FOR THE LINK, THEN PRESS AGAIN", AvState.Danger, AvUiCue.Caution); return false; }
        sendRequest = id;
        sendAt = SupportManager.MissionNow();
        Say("TRANSMIT SENT — STAND BY FOR THE HOST", AvState.Info, AvUiCue.Press);
        return true;
    }

    private void OnReply(SpaceReply reply)
    {
        if (reply.Kind == SpaceCommandKind.Mark && reply.RequestId == markRequest && markRequest != 0)
        {
            markRequest = 0;
            if (reply.Verdict != MarkVerdict.Confirmed) chainTrack = 0;
            string words = SpaceFeedRules.MarkWords(reply.Verdict, reply.Replayed);
            bool good = reply.Verdict == MarkVerdict.Confirmed && !reply.Replayed;
            AvState markTone = good ? AvState.Ready : reply.Verdict == MarkVerdict.Neutral || reply.Verdict == MarkVerdict.Decoy || reply.Replayed ? AvState.Caution : AvState.Danger;
            Say(words, markTone, good ? AvUiCue.Confirm : AvUiCue.Caution);
        }
        else if ((reply.Kind == SpaceCommandKind.SendTasked || reply.Kind == SpaceCommandKind.SendOrbitalIntel) &&
            reply.RequestId == sendRequest && sendRequest != 0)
        {
            sendRequest = 0;
            bool posted = reply.Tasked == TaskedOutcome.Posted;
            if (!reply.Replayed)
            {
                if (posted) postedAt = SupportManager.MissionNow();
            }
            string receipt = posted && reply.Kind == SpaceCommandKind.SendOrbitalIntel
                ? (reply.Replayed ? "EARLIER · " : "") + "INTEL ON MIS · JOB " + reply.CallId
                : SpaceFeedRules.SendWords(reply.Tasked, reply.Detail, reply.Replayed);
            Say(receipt, posted && !reply.Replayed ? AvState.Ready : AvState.Danger,
                posted && !reply.Replayed ? AvUiCue.Confirm : AvUiCue.Caution);
        }
    }
}

internal sealed partial class SpaceFeedController
{
    internal bool TryWords(float now, out string words, out AvState tone)
    {
        words = feedWords;
        tone = feedTone;
        return words.Length > 0 && now - feedWordsAt < WordsHold;
    }

    internal CollectionReportView CollectionReport(float now)
    {
        var result = new CollectionReportView { Title = "NO PRODUCT RECEIVED", Summary = "BOOK A PASS TO CUE THE SQUAD" };
        bool optical = TryCollectedLook(BirdKind.Optical, now, out GlobalPosition eo, out float eoAt);
        bool radar = TryCollectedLook(BirdKind.Radar, now, out GlobalPosition sar, out float sarAt);
        if (!optical && !radar)
        {
            var ops = manager.OpsMirror;
            if (ops.Known && ops.State.Active && ops.State.Faction == lastFaction)
            {
                foreach (OpsSlotRow slot in ops.State.Slots)
                {
                    if (slot.Pass.Status != OrbitCollection.Queued) continue;
                    result.Title = "COLLECTION SCHEDULED";
                    result.Summary = "RETURN EXPECTED AFTER ACQUISITION";
                    break;
                }
            }
            return result;
        }
        bool useRadar = radar && (!optical || sarAt >= eoAt);
        GlobalPosition aim = useRadar ? sar : eo;
        BirdKind kind = useRadar ? BirdKind.Radar : BirdKind.Optical;
        result.Title = useRadar ? "RADAR RETURN" : "OPTICAL RETURN";
        result.Grid = OpsKit.Grid(aim.x, aim.z);

        var space = manager.SpaceMirror.State;
        if (!manager.SpaceMirror.Known || !space.Feed)
        {
            result.Summary = "WAITING FOR DOWNLINK";
            return result;
        }
        float radius = useRadar ? settings.SarSceneRadius.Value : settings.OpticalSceneRadius.Value;
        FeedContact lead = default;
        for (int i = 0; i < space.Contacts.Count; i++)
        {
            FeedContact contact = space.Contacts[i];
            if (contact.Source != kind || !contact.Booked || contact.Class != ProbableClass.Hostile || contact.Expires <= now) continue;
            double dx = contact.X - aim.x, dz = contact.Z - aim.z;
            if (dx * dx + dz * dz > (double)radius * radius) continue;
            if (lead.Id == 0 || contact.Percent > lead.Percent || (contact.Percent == lead.Percent && contact.Expires > lead.Expires))
                lead = contact;
        }
        if (lead.Id == 0)
        {
            result.Summary = "NO HOSTILE FIX AVAILABLE · REVIEW DOWNLINK";
            return result;
        }

        result.Title = "HOSTILE FIX · " + (useRadar ? "RADAR" : "OPTICAL");
        result.Grid = OpsKit.Grid(lead.X, lead.Z);
        result.ContactId = lead.Id;
        result.FreshUntil = lead.Expires;
        result.Summary = lead.Percent > 0 ? lead.Percent + "% CONFIDENCE" : "AWAITING HOST CONFIRMATION";
        foreach (FeedPost post in space.Posts)
        {
            if (post.Points == null || post.Expires <= now) continue;
            foreach (FeedPoint point in post.Points)
            {
                if (point.Source != kind || Math.Abs(lead.X - point.X) > 25f || Math.Abs(lead.Z - point.Z) > 25f) continue;
                result.Summary = "MIS JOB " + post.CallId + " ON THE BOARD";
                result.SendRefusal = "ALREADY ON MIS";
                return result;
            }
        }
        if (chainTrack != 0 || markRequest != 0 || sendRequest != 0) result.SendRefusal = "WAITING FOR HOST";
        else if (space.Family == SpaceFamilyState.Dark) result.SendRefusal = "DOWNLINK OFFLINE";
        else if (space.LiveMarks >= SpaceWire.MaxMarks && !MarkedId(lead.Id)) result.SendRefusal = "MARK CAPACITY FULL";
        result.CanSend = result.SendRefusal == null;
        return result;
    }

    internal bool SendOrbitalTarget(int contactId)
    {
        float now = SupportManager.MissionNow();
        CollectionReportView report = CollectionReport(now);
        if (contactId <= 0 || report.ContactId != contactId || !report.CanSend) return false;
        Touch();
        if (MarkedId(contactId)) return SendMarks(contactId, single: true);
        RequestMark(contactId);
        if (markRequest == 0) return false;
        chainTrack = contactId;
        chainAt = now;
        chainSingle = true;
        return true;
    }
}
