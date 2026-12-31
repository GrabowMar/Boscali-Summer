using System.Collections.Generic;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

internal enum CommsTool : byte
{
    None = 0,
    Ping,
    Pen,
    Line,
    Arrow,
    Circle,
    Box,
    Label,
    Eraser,
    Measure,
}

/// <summary>
/// Runs team comms every frame: turns mouse actions on the map into pings, strokes and rulers, asks the host for the board,
/// and plays the HUD notice and sound.
/// </summary>
internal sealed class CommsService : MonoBehaviour, ITickRunner, ISceneService
{
    public const string PickerOwner = "boscali.comms";
    private const string HudChannel = "comms";

    private const float ShapeMinimumPixels = 6f;
    private const float PenStepPixels = 3f;
    private const float EraseRadiusPixels = 16f;
    private const int MaxRawPenPoints = 4096;
    private const float SyncRetrySeconds = 5f;
    private const float SyncGapSeconds = CommsAuthority.SyncGapSeconds + 0.5f;
    private const float SilentHostSeconds = 8f;
    private const float SoundGapSeconds = 0.35f;
    private const float FollowSeconds = 0.1f;

    private CommsSettings settings;
    private CommsNet net;
    private ManualLogSource logger;
    private bool enabledSetting;
    private bool allowAllChannel;
    private bool allowDrawing;
    private bool hudNotices;
    private bool pingSound;
    private KeyCode drawHoldKey;
    private int pingSeconds;
    private int stickerSeconds;
    private int drawingSeconds;
    private bool moduleAllowed;
    private bool subscribedProfile;

    public bool BlocksBoxSelection => CommsInput.Typing() ||
        CommsInput.GestureActive ||
        (CommsInput.DrawHoldKey != KeyCode.None && Input.GetKey(CommsInput.DrawHoldKey));

    public bool CanQuickCall => settings != null && enabledSetting && moduleAllowed;

    public bool PanelOpen;

    private readonly CommsAuthority authority = new CommsAuthority();
    private readonly CommsClientState client = new CommsClientState();
    private readonly List<CommsOutbound> outbox = new List<CommsOutbound>(32);
    private readonly List<CommsArrival> arrivals = new List<CommsArrival>(8);
    private readonly List<float> penPoints = new List<float>(512);

    public CommsTool Tool { get; private set; }
    public int PingKind;
    public int PenInk = 1;
    public int PenWidth = 1;
    public CommsChannel Channel { get; private set; }
    public string LabelText = "";

    private bool pressTracked;
    private Vector2 pressScreen;
    private bool gesture;
    private int gestureButton;
    private CommsTool gestureTool;
    private Vector2 lastPenScreen;
    private float anchorX, anchorZ, currentX, currentZ;

    private int lastFaction = int.MinValue;
    private bool syncWanted = true;
    private bool awaitingSnapshot;
    private float nextSync;
    private float syncSentAt;
    private float lastSyncSent = float.NegativeInfinity;
    private float heardAt = float.NegativeInfinity;
    private bool wasEnabled;
    private bool wasServer;
    private bool wasClientActive;
    private float nextSound;
    private float nextFollow;

    public CommsClientState State => client;
    public ulong LocalId => client.LocalId;
    public int LocalFaction { get; private set; }
    public bool IsHost => GameAccess.IsServer();
    public bool Online => GameAccess.IsServer() || (net != null && net.ClientActive);
    public bool HostSilent { get; private set; }

    public bool HasMeasure { get; private set; }
    public float MeasureAX { get; private set; }
    public float MeasureAZ { get; private set; }
    public float MeasureBX { get; private set; }
    public float MeasureBZ { get; private set; }

    public bool PreviewActive => gesture;
    public CommsTool PreviewTool => gestureTool;
    public IReadOnlyList<float> PreviewPen => penPoints;
    public float PreviewAX => anchorX;
    public float PreviewAZ => anchorZ;
    public float PreviewBX => currentX;
    public float PreviewBZ => currentZ;

    public float HighlightX { get; private set; }
    public float HighlightZ { get; private set; }
    public float HighlightUntil { get; private set; }

    public void Configure(CommsSettings config, CommsNet transport, ManualLogSource log)
    {
        UnsubscribeSettings();
        settings = config;
        net = transport;
        logger = log;
        if (settings != null)
        {
            settings.Enabled.SettingChanged += OnSettingsChanged;
            settings.AllowAllChannel.SettingChanged += OnSettingsChanged;
            settings.AllowDrawing.SettingChanged += OnSettingsChanged;
            settings.HudNotices.SettingChanged += OnSettingsChanged;
            settings.PingSound.SettingChanged += OnSettingsChanged;
            settings.DrawHoldKey.SettingChanged += OnSettingsChanged;
            settings.PingSeconds.SettingChanged += OnSettingsChanged;
            settings.StickerSeconds.SettingChanged += OnSettingsChanged;
            settings.DrawingSeconds.SettingChanged += OnSettingsChanged;
        }
        if (!subscribedProfile)
        {
            MissionProfile.Changed += OnMissionProfileChanged;
            subscribedProfile = true;
        }
        RefreshCachedSettings();
        RefreshModuleAllowed();
    }

    private void OnSettingsChanged(object sender, System.EventArgs e) => RefreshCachedSettings();
    private void OnMissionProfileChanged() => RefreshModuleAllowed();

    private void RefreshModuleAllowed() => moduleAllowed = MissionProfile.AllowsModule("comms");

    private void RefreshCachedSettings()
    {
        if (settings == null)
        {
            enabledSetting = allowAllChannel = allowDrawing = hudNotices = pingSound = false;
            drawHoldKey = KeyCode.None;
            pingSeconds = stickerSeconds = drawingSeconds = 0;
            return;
        }
        enabledSetting = settings.Enabled.Value;
        allowAllChannel = settings.AllowAllChannel.Value;
        allowDrawing = settings.AllowDrawing.Value;
        hudNotices = settings.HudNotices.Value;
        pingSound = settings.PingSound.Value;
        drawHoldKey = settings.DrawHoldKey.Value;
        pingSeconds = settings.PingSeconds.Value;
        stickerSeconds = settings.StickerSeconds.Value;
        drawingSeconds = settings.DrawingSeconds.Value;
    }

    private void UnsubscribeSettings()
    {
        if (settings != null)
        {
            settings.Enabled.SettingChanged -= OnSettingsChanged;
            settings.AllowAllChannel.SettingChanged -= OnSettingsChanged;
            settings.AllowDrawing.SettingChanged -= OnSettingsChanged;
            settings.HudNotices.SettingChanged -= OnSettingsChanged;
            settings.PingSound.SettingChanged -= OnSettingsChanged;
            settings.DrawHoldKey.SettingChanged -= OnSettingsChanged;
            settings.PingSeconds.SettingChanged -= OnSettingsChanged;
            settings.StickerSeconds.SettingChanged -= OnSettingsChanged;
            settings.DrawingSeconds.SettingChanged -= OnSettingsChanged;
        }
        if (subscribedProfile)
        {
            MissionProfile.Changed -= OnMissionProfileChanged;
            subscribedProfile = false;
        }
    }

    private void OnDestroy() => UnsubscribeSettings();

    public void ResetForScene()
    {
        authority.Reset();
        client.Clear();
        outbox.Clear();
        arrivals.Clear();
        net?.ResetScene();
        EndGesture();
        pressTracked = false;
        Tool = CommsTool.None;
        MapPicker.Disarm(PickerOwner);
        CommsInput.Reset();
        HasMeasure = false;
        HighlightUntil = 0f;
        Channel = CommsChannel.Team;
        lastFaction = int.MinValue;
        syncWanted = true;
        awaitingSnapshot = false;
        HostSilent = false;
        nextSync = 0f;
        lastSyncSent = heardAt = float.NegativeInfinity;
    }

    public void Teardown()
    {
        UnsubscribeSettings();
        MapPicker.Disarm(PickerOwner);
        CommsInput.Reset();
        CommsInput.DrawHoldKey = KeyCode.None;
    }

    public void OnTransportChanged()
    {
        syncWanted = true;
        nextSync = 0f;
    }

    public void Tick(float dt)
    {
        if (settings == null) return;
        bool server = GameAccess.IsServer();
        if (wasServer && !server) net?.ClearRoster();
        wasServer = server;

        bool clientActive = net != null && net.ClientActive;
        if (!wasClientActive && clientActive) OnTransportChanged();
        wasClientActive = clientActive;

        if (!enabledSetting || !moduleAllowed)
        {
            if (wasEnabled) ResetForScene();
            wasEnabled = false;
            CommsInput.DrawHoldKey = KeyCode.None;
            return;
        }
        wasEnabled = true;

        float now = Time.unscaledTime;
        if (server)
        {
            outbox.Clear();
            authority.Tick(now);
            Dispatch();
        }

        UpdateIdentity(now);
        client.Tick(now);

        if (Application.isBatchMode) return;
        FollowCallers(now);
        Announce(now);
        UpdateInput(now);
    }

    private void FollowCallers(float now)
    {
        if (now < nextFollow) return;
        nextFollow = now + FollowSeconds;
        IReadOnlyList<CommsItem> items = client.Board.Items;
        for (int i = 0; i < items.Count; i++)
        {
            CommsItem item = items[i];
            if (!item.IsCall || !CommsIdentity.TryAircraft(item.Author, out Aircraft aircraft)) continue;
            GlobalPosition at = aircraft.transform.position.ToGlobalPosition();
            int qx = StrokeCodec.Quantise(at.x);
            int qz = StrokeCodec.Quantise(at.z);
            if (item.Points != null && item.Points.Length == 2)
            {
                item.Points[0] = qx;
                item.Points[1] = qz;
            }
            else
            {
                item.Points = new[] { qx, qz };
            }
            item.Height = (float)at.y;
        }
    }

    public bool Submit(CommsIntent intent)
    {
        if (settings == null || !enabledSetting || !moduleAllowed) return false;
        float now = Time.unscaledTime;

        bool cockpit = intent.Op == CommsOp.Place || intent.Op == CommsOp.Call;
        if (cockpit) client.WatchRefusal(now);
        if (GameAccess.IsServer())
        {
            if (!CommsIdentity.TryLocal(out Player local)) return false;
            authority.Rules = ReadRules();
            outbox.Clear();
            authority.Handle(Sender(local, moderator: true), intent, now, outbox);
            Dispatch();
            return true;
        }
        if (net != null && net.SendUp(intent)) return true;
        client.SetNotice("NOT CONNECTED TO A HOST", true, now, hud: cockpit);
        return false;
    }

    public void HandleRemote(Player player, CommsIntent intent)
    {
        if (settings == null || !enabledSetting || !moduleAllowed || player == null) return;
        authority.Rules = ReadRules();
        outbox.Clear();
        authority.Handle(Sender(player, moderator: false), intent, Time.unscaledTime, outbox);
        Dispatch();
    }

    public void ApplyRemote(CommsEnvelope envelope)
    {
        if (settings == null || !enabledSetting || !moduleAllowed) return;
        float now = Time.unscaledTime;
        Heard(envelope, now);
        client.Apply(envelope, now);
    }

    private void Heard(CommsEnvelope envelope, float now)
    {
        heardAt = now;
        HostSilent = false;
        if (envelope.Event == CommsEvent.Reset && (envelope.Flags & CommsFlags.Snapshot) != 0)
        {
            awaitingSnapshot = false;
        }
        else if (envelope.Event == CommsEvent.Notice && (envelope.Flags & CommsFlags.Retry) != 0)
        {
            awaitingSnapshot = false;
            syncWanted = true;
            nextSync = Mathf.Max(now, lastSyncSent + SyncGapSeconds);
        }
    }

    private void Dispatch()
    {
        if (outbox.Count == 0) return;
        bool hasLocal = CommsIdentity.TryLocal(out Player local);
        ulong localId = hasLocal ? PlayerIdentity.Of(local) : 0UL;
        int faction = hasLocal ? CommsIdentity.Faction(local) : 0;
        float now = Time.unscaledTime;
        for (int i = 0; i < outbox.Count; i++)
        {
            CommsOutbound outbound = outbox[i];
            net?.Route(outbound);
            if (!hasLocal || !outbound.Reaches(localId, faction)) continue;
            Heard(outbound.Envelope, now);
            client.Apply(outbound.Envelope, now);
        }
        outbox.Clear();
    }

    private static CommsSender Sender(Player player, bool moderator) => new CommsSender
    {
        Id = PlayerIdentity.Of(player),
        Name = CommsIdentity.Name(player),
        Faction = CommsIdentity.Faction(player),
        Moderator = moderator,
    };

    private CommsRules ReadRules() => new CommsRules
    {
        PingSeconds = pingSeconds,
        StickerSeconds = stickerSeconds,
        DrawingSeconds = drawingSeconds,
        AllowAllChannel = allowAllChannel,
        AllowDrawing = allowDrawing,
    };

    private void UpdateIdentity(float now)
    {
        if (awaitingSnapshot && now - syncSentAt > SilentHostSeconds)
        {
            awaitingSnapshot = false;
            syncWanted = true;
            if (heardAt >= syncSentAt)
            {
                nextSync = now;
            }
            else
            {
                if (!HostSilent)
                    logger?.LogWarning("[COMMS] The host did not answer a snapshot request; comms need Boscali Summer with COMMS enabled on the host.");
                HostSilent = true;
                nextSync = now + SyncRetrySeconds * 3f;
            }
        }

        if (!CommsIdentity.TryLocal(out Player local)) return;
        client.LocalId = PlayerIdentity.Of(local);
        LocalFaction = CommsIdentity.Faction(local);
        if (LocalFaction != lastFaction)
        {
            if (lastFaction != int.MinValue) client.ForgetSide();
            lastFaction = LocalFaction;
            client.LocalFaction = LocalFaction;
            syncWanted = true;
            nextSync = Mathf.Max(now, lastSyncSent + SyncGapSeconds);
        }
        bool host = GameAccess.IsServer();
        if (!host && NetHub.ServerSilent)
        {
            awaitingSnapshot = false;
            syncWanted = true;
            HostSilent = true;
            nextSync = now + SyncRetrySeconds;
            return;
        }
        if (!syncWanted || now < nextSync) return;
        nextSync = now + SyncRetrySeconds;

        if (!host && (net == null || !net.ClientActive)) return;

        lastSyncSent = now;
        syncWanted = false;
        if (!Submit(new CommsIntent { Op = CommsOp.Sync }))
        {
            syncWanted = true;
            return;
        }
        if (host)
        {
            HostSilent = false;
            return;
        }
        awaitingSnapshot = true;
        syncSentAt = now;
    }

    private void Announce(float now)
    {
        arrivals.Clear();
        client.DrainArrivals(arrivals);
        if (arrivals.Count == 0) return;

        bool sound = false;
        bool notices = hudNotices;
        bool fromAircraft = GameAccess.TryGetLiveLocalAircraft(out Aircraft aircraft, allowEjected: true);
        GlobalPosition self = fromAircraft ? aircraft.transform.position.ToGlobalPosition() : default;
        for (int i = 0; i < arrivals.Count; i++)
        {
            CommsArrival arrival = arrivals[i];
            if (notices)
            {
                string detail = !arrival.HasPosition ? arrival.Detail
                    : fromAircraft ? CommsText.BearingRange(self.x, self.z, arrival.X, arrival.Z, VanillaHudStyle.Metric)
                    : CommsText.Grid(arrival.X, arrival.Z);
                HudBus.Notice(HudChannel, HudToneOf(arrival.Tone), arrival.Text, detail);
            }
            sound |= arrival.Sound;
        }
        if (sound && pingSound && now >= nextSound)
        {
            nextSound = now + SoundGapSeconds;
            AvUiSound.Play(AvUiCue.Press);
        }
    }

    private static HudTone HudToneOf(CommsTone tone)
    {
        switch (tone)
        {
            case CommsTone.Danger: return HudTone.Warning;
            case CommsTone.Caution: return HudTone.Caution;
            default: return HudTone.Info;
        }
    }

    private void UpdateInput(float now)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        bool mapOpen = map != null && map.mapImage != null && DynamicMap.mapMaximized;
        bool allowDraw = settings != null && allowDrawing;
        CommsInput.DrawHoldKey = mapOpen && allowDraw ? drawHoldKey : KeyCode.None;
        if (!mapOpen)
        {
            CancelGesture();
            pressTracked = false;
            if (Tool != CommsTool.None) SetTool(CommsTool.None);
            return;
        }
        if (!PanelOpen && Tool != CommsTool.None) SetTool(CommsTool.None);

        if (Tool != CommsTool.None && !MapPicker.IsOwner(PickerOwner)) Tool = CommsTool.None;

        if (CommsInput.Typing())
        {
            CancelGesture();
            pressTracked = false;
            return;
        }

        if (MapTool.CancelPressed() && (Tool != CommsTool.None || gesture))
        {
            CancelGesture();
            SetTool(CommsTool.None);
            return;
        }

        if (gesture)
        {
            if (Input.GetMouseButton(gestureButton)) ContinueGesture(map);
            else FinishGesture(map);
            return;
        }

        KeyCode hold = drawHoldKey;
        if (Input.GetMouseButtonDown(0) && !IsDrawTool(Tool) && hold != KeyCode.None && Input.GetKey(hold) && !PickerHeldByOther() &&
            TryCursor(map, out float hx, out float hz))
        {
            pressTracked = false;
            pressScreen = Input.mousePosition;
            gestureButton = 0;
            BeginGesture(CommsTool.Pen, hx, hz);
            return;
        }

        if (Input.GetMouseButtonDown(MapTool.Button) && Tool != CommsTool.None)
        {
            pressTracked = false;
            if (!TryCursor(map, out float x, out float z)) return;
            pressTracked = true;
            pressScreen = Input.mousePosition;
            gestureButton = MapTool.Button;
            if (IsDrawTool(Tool)) BeginGesture(Tool, x, z);
            return;
        }

        if (pressTracked && Input.GetMouseButtonUp(MapTool.Button))
        {
            pressTracked = false;
            if (!MapTool.IsClick(pressScreen, Input.mousePosition)) return;
            if (TryCursor(map, out float x, out float z)) PointAction(map, x, z, now);
        }
    }

    private void BeginGesture(CommsTool tool, float x, float z)
    {
        if (tool != CommsTool.Measure && !allowDrawing)
        {
            client.SetNotice("DRAWING IS OFF ON THIS SERVER", true, Time.unscaledTime, hud: true);
            return;
        }
        gesture = true;
        gestureTool = tool;
        CommsInput.GestureActive = true;
        anchorX = currentX = x;
        anchorZ = currentZ = z;
        penPoints.Clear();
        penPoints.Add(x);
        penPoints.Add(z);
        lastPenScreen = Input.mousePosition;
    }

    private void ContinueGesture(DynamicMap map)
    {
        if (!TryCursor(map, out float x, out float z)) return;
        currentX = x;
        currentZ = z;
        if (gestureTool != CommsTool.Pen) return;
        Vector2 screen = Input.mousePosition;
        if ((screen - lastPenScreen).sqrMagnitude < PenStepPixels * PenStepPixels) return;
        lastPenScreen = screen;
        penPoints.Add(x);
        penPoints.Add(z);
        if (penPoints.Count >= MaxRawPenPoints * 2) FinishGesture(map);
    }

    private void FinishGesture(DynamicMap map)
    {
        CommsTool tool = gestureTool;
        bool moved = ((Vector2)Input.mousePosition - pressScreen).sqrMagnitude >= ShapeMinimumPixels * ShapeMinimumPixels;
        float[] pen = tool == CommsTool.Pen ? penPoints.ToArray() : null;
        EndGesture();
        pressTracked = false;

        switch (tool)
        {
            case CommsTool.Pen:
                SubmitStroke(map, pen, TakeChannel());
                break;
            case CommsTool.Measure:
                if (!moved) return;
                HasMeasure = true;
                MeasureAX = anchorX;
                MeasureAZ = anchorZ;
                MeasureBX = currentX;
                MeasureBZ = currentZ;
                break;
            case CommsTool.Line:
            case CommsTool.Arrow:
            case CommsTool.Circle:
            case CommsTool.Box:
                if (!moved) return;
                float[][] shape = CommsShapes.Build(ShapeOf(tool), anchorX, anchorZ, currentX, currentZ);
                CommsChannel channel = TakeChannel();
                for (int i = 0; i < shape.Length; i++) SubmitStroke(map, shape[i], channel);
                break;
        }
    }

    private void SubmitStroke(DynamicMap map, float[] xz, CommsChannel channel)
    {
        if (xz == null || xz.Length < 4) return;
        float[] thin = StrokeCodec.Simplify(xz, MetresPerPixel(map) * 1.2f);
        int[] points = StrokeCodec.Encode(thin);
        if (points.Length < 4) return;
        Submit(new CommsIntent
        {
            Op = CommsOp.Place,
            Kind = (byte)CommsItemKind.Stroke,
            Channel = channel,
            Style = (byte)Mathf.Clamp(PenInk, 0, CommsCatalog.Pens.Length - 1),
            Size = (byte)Mathf.Clamp(PenWidth, 0, CommsCatalog.PenWidths.Length - 1),
            Points = points,
        });
    }

    private void PointAction(DynamicMap map, float x, float z, float now)
    {
        switch (Tool)
        {
            case CommsTool.Ping:
                PlacePoint(CommsItemKind.Ping, PingKind, x, z, null, TakeChannel());
                break;
            case CommsTool.Label:
                string text = CommsText.Clean(LabelText, CommsText.MaxLabel);
                if (text.Length == 0)
                {
                    client.SetNotice("TYPE THE LABEL IN THE COMMS PANEL FIRST", true, now);
                    return;
                }
                PlacePoint(CommsItemKind.Label, 0, x, z, text, TakeChannel());
                break;
            case CommsTool.Eraser:
                float radius = MetresPerPixel(map) * EraseRadiusPixels;
                CommsItem hit = client.Board.Nearest(x, z, radius, IsHost ? (ulong?)null : LocalId);
                if (hit == null)
                {
                    client.SetNotice(IsHost ? "NOTHING TO ERASE THERE" : "NONE OF YOUR MARKS THERE", false, now);
                    return;
                }
                Submit(new CommsIntent { Op = CommsOp.Erase, Target = hit.Id });
                break;
        }
    }

    private void PlacePoint(CommsItemKind kind, int style, float x, float z, string text, CommsChannel channel)
    {
        Submit(new CommsIntent
        {
            Op = CommsOp.Place,
            Kind = (byte)kind,
            Channel = channel,
            Style = (byte)Mathf.Max(0, style),
            Points = StrokeCodec.Point(x, z),
            Text = text,
        });
    }

    private void EndGesture()
    {
        gesture = false;
        CommsInput.GestureActive = false;
        penPoints.Clear();
    }

    private void CancelGesture()
    {
        if (gesture) EndGesture();
    }

    private static bool TryCursor(DynamicMap map, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (map == null || CommsInput.OverForeignUi(map)) return false;
        if (!map.TryGetCursorCoordinates(out GlobalPosition position)) return false;
        x = position.x;
        z = position.z;
        return !float.IsNaN(x) && !float.IsNaN(z) && !float.IsInfinity(x) && !float.IsInfinity(z);
    }

    public static float MetresPerPixel(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return 50f;
        float factor = map.mapDisplayFactor;
        float scale = Mathf.Abs(map.mapImage.transform.lossyScale.x);
        float product = factor * scale;
        return product > 1e-6f && !float.IsNaN(product) ? 1f / product : 50f;
    }

    private static bool PickerHeldByOther() => MapPicker.IsBusy && !MapPicker.IsOwner(PickerOwner);

    public static bool IsDrawTool(CommsTool tool) =>
        tool == CommsTool.Pen || tool == CommsTool.Line || tool == CommsTool.Arrow ||
        tool == CommsTool.Circle || tool == CommsTool.Box || tool == CommsTool.Measure;

    private static CommsShape ShapeOf(CommsTool tool)
    {
        switch (tool)
        {
            case CommsTool.Arrow: return CommsShape.Arrow;
            case CommsTool.Circle: return CommsShape.Circle;
            case CommsTool.Box: return CommsShape.Box;
            default: return CommsShape.Line;
        }
    }

    public void ToggleTool(CommsTool tool) => SetTool(Tool == tool ? CommsTool.None : tool);

    public void SetTool(CommsTool tool)
    {
        if (tool == CommsTool.None)
        {
            Tool = CommsTool.None;
            MapPicker.Disarm(PickerOwner);
            return;
        }
        if (tool != CommsTool.Measure && IsDrawTool(tool) && settings != null && !allowDrawing)
        {
            client.SetNotice("DRAWING IS OFF ON THIS SERVER", true, Time.unscaledTime);
            return;
        }
        if (tool == Tool) return;
        if (!MapPicker.TryArm(PickerOwner, MapPicker.GestureRight, Prompt(tool)))
        {
            client.SetNotice("THE MAP IS BUSY WITH ANOTHER ORDER. FINISH OR CANCEL IT", true, Time.unscaledTime);
            return;
        }
        Tool = tool;
        if (tool != CommsTool.Measure) HasMeasure = false;
    }

    public string Prompt(CommsTool tool)
    {
        switch (tool)
        {
            case CommsTool.Ping: return "PING · RIGHT-CLICK THE MAP · " + CommsCatalog.Pings[Mathf.Clamp(PingKind, 0, CommsCatalog.Pings.Length - 1)].Code;
            case CommsTool.Pen: return "PEN · RIGHT-DRAG ON THE MAP";
            case CommsTool.Line: return "LINE · RIGHT-DRAG FROM START TO END";
            case CommsTool.Arrow: return "ARROW · RIGHT-DRAG FROM TAIL TO TIP";
            case CommsTool.Circle: return "CIRCLE · RIGHT-DRAG FROM CENTRE TO EDGE";
            case CommsTool.Box: return "BOX · RIGHT-DRAG CORNER TO CORNER";
            case CommsTool.Label: return "LABEL · RIGHT-CLICK THE MAP TO PLACE \"" + CommsText.Clean(LabelText, CommsText.MaxLabel) + "\"";
            case CommsTool.Eraser: return IsHost ? "ERASE · RIGHT-CLICK ANY MARK" : "ERASE · RIGHT-CLICK ONE OF YOUR MARKS";
            case CommsTool.Measure: return "MEASURE · RIGHT-DRAG FOR RANGE AND BEARING. ONLY YOU SEE IT";
            default: return null;
        }
    }

    public void Call(int call)
    {
        if (!CommsCatalog.ValidCall(call)) return;
        int[] points = null;
        uint altitude = 0u;
        if (CommsCatalog.Calls[call].MarksPosition &&
            GameAccess.TryGetLiveLocalAircraft(out Aircraft aircraft))
        {
            GlobalPosition at = aircraft.transform.position.ToGlobalPosition();
            points = StrokeCodec.Point(at.x, at.z);
            altitude = (uint)Mathf.Clamp(Mathf.RoundToInt((float)at.y), 0, CommsAuthority.MaxCallAltitude);
        }
        Submit(new CommsIntent
        {
            Op = CommsOp.Call,
            Channel = CommsChannel.Team,
            Style = (byte)call,
            Points = points,
            Target = altitude,
        });
    }

    public void Undo()
    {
        CommsItem latest = client.Board.LatestBy(LocalId);
        if (latest == null)
        {
            client.SetNotice("NOTHING OF YOURS TO UNDO", false, Time.unscaledTime);
            return;
        }
        Submit(new CommsIntent { Op = CommsOp.Erase, Target = latest.Id });
    }

    public void ClearMine() => Submit(new CommsIntent { Op = CommsOp.ClearMine });

    public void ClearAll() => Submit(new CommsIntent { Op = CommsOp.ClearAll });

    public void ToggleChannel()
    {
        if (Channel == CommsChannel.Team && !allowAllChannel)
        {
            client.SetNotice("THE HOST HAS THE ALL CHANNEL OFF", true, Time.unscaledTime);
            return;
        }
        Channel = Channel == CommsChannel.Team ? CommsChannel.All : CommsChannel.Team;
    }

    private CommsChannel TakeChannel()
    {
        CommsChannel channel = Channel;
        Channel = CommsChannel.Team;
        return channel;
    }

    public void ClearMeasure() => HasMeasure = false;
}
