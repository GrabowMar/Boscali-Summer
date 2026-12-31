using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed class KaijuConfig
{
    public ConfigEntry<bool> Enabled;
    public ConfigEntry<float> Toughness;
    public ConfigEntry<float> SummonDistanceKm;
    public ConfigEntry<float> WeakSpotScale;
    public Func<string> Summon, Dismiss;
    public Action Defeated;
    private string result = "";

    public void Draw(ConfigEntryBase entry)
    {
        bool enabled = GUI.enabled;
        try
        {
            GUI.enabled = enabled && Summon != null;
            if (GUILayout.Button("SUMMON KAIJU")) result = Summon();
            GUI.enabled = enabled && Dismiss != null;
            if (GUILayout.Button("Dismiss")) result = Dismiss();
        }
        finally { GUI.enabled = enabled; }
        GUILayout.Label(Summon == null ? "Enable Kaiju and restart the game." : result);
    }
}

internal sealed class KaijuDirector : ITickRunner, ISceneService, IDisposable
{
    public static KaijuDirector Instance { get; private set; }

    private KaijuConfig settings;
    private KaijuBrain brain;
    private KaijuBody remote;
    private byte gen;
    private float nextSend;
    private bool kaijuEnabled = true;
    private bool profileAllowsKaiju = true;

    public KaijuBrain Brain => brain;
    public KaijuBody Body => brain != null ? brain.Body : remote;
    public bool IsActive => settings != null && kaijuEnabled &&
        SpookBosses.Enabled && profileAllowsKaiju;
    public bool Dead => Body != null && Body.Move == KaijuMove.Death;
    public int Generation => Body != null ? Body.Gen : -1;
    public event Action Defeated;

    public void Configure(KaijuConfig kaijuSettings)
    {
        if (settings != null)
        {
            if (settings.Enabled != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
            settings.Defeated -= OnDefeated;
        }
        MissionProfile.Changed -= OnProfileChanged;
        settings = kaijuSettings;
        kaijuEnabled = settings.Enabled == null || settings.Enabled.Value;
        RefreshProfile();
        if (settings.Enabled != null) settings.Enabled.SettingChanged += OnEnabledChanged;
        MissionProfile.Changed += OnProfileChanged;
        settings.Summon = Summon;
        settings.Dismiss = Dismiss;
        settings.Defeated += OnDefeated;
        KaijuBody.SpotScaleSetting = () => settings.WeakSpotScale.Value;
        Instance = this;
    }

    private void OnEnabledChanged(object sender, EventArgs e) =>
        kaijuEnabled = settings == null || settings.Enabled == null || settings.Enabled.Value;

    private void OnProfileChanged() => RefreshProfile();

    private void RefreshProfile() =>
        profileAllowsKaiju = MissionProfile.AllowsModule("kaiju") && MissionProfile.AllowsModule("spooktober");

    private void OnDefeated() => Defeated?.Invoke();

    public void Dispose()
    {
        ResetForScene();
        MissionProfile.Changed -= OnProfileChanged;
        if (settings != null)
        {
            if (settings.Enabled != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
            settings.Defeated -= OnDefeated;
            settings.Summon = settings.Dismiss = null;
            settings = null;
        }
        kaijuEnabled = true;
        profileAllowsKaiju = true;
        Defeated = null;
        KaijuBody.SpotScaleSetting = null;
        KaijuAssets.Release();
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public void ResetForScene()
    {
        if (brain != null)
        {
            brain.Despawn();
            if (brain.Body != null) UnityEngine.Object.Destroy(brain.Body.gameObject);
            brain = null;
        }
        ClearReplica();
        KaijuNet.ClearThrottles();
        nextSend = 0f;
    }

    private void ClearReplica()
    {
        if (remote != null) UnityEngine.Object.Destroy(remote.gameObject);
        remote = null;
    }

    public void Tick(float dt)
    {
        if (!IsActive)
        {
            if (remote != null) ClearReplica();
            if (brain != null) Dismiss();
            return;
        }
        if (brain == null) return;
        if (!GameAccess.IsServer() || !MissionManager.IsRunning)
        {
            Dismiss();
            return;
        }
        brain.Tick(Time.deltaTime);
        if (brain.Body != null) brain.Body.Driver = brain.Driver;
        if (brain.Finished)
        {
            Dismiss();
            return;
        }
        if (Time.time < nextSend) return;
        nextSend = Time.time + 0.1f;
        Broadcast();
    }

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        KaijuBody body = Instance != null ? Instance.Body : null;
        title = detail = null;
        bar = -1f;
        tone = HudTone.Info;
        // The driver's own screen says all this and more.
        if (body == null || !Instance.IsActive || Instance.Dead || KaijuDrive.Driving) return false;
        title = "KAIJU";
        bar = body.Health(KaijuZone.Core);
        bool open = KaijuBeast.Taken(KaijuZone.Core, body.Heat, body.Broken) > 0f;
        detail = (open ? "CORE OPEN · " : "CORE SHUT · ") + KaijuBeast.Count(body.Broken) + "/" + (KaijuBeast.Zones - 1) + " PLATES";
        tone = open ? HudTone.Warning : HudTone.Caution;
        return true;
    }

    public string CannotSummon()
    {
        if (!IsActive) return "Kaiju is switched off for this mission.";
        if (!GameAccess.IsServer() || !MissionManager.IsRunning) return "Host a running mission first.";
        if (SummonEye() == null) return "No aircraft or camera to summon in front of.";
        if (KaijuAssets.Body == null) return "The kaiju art bundle is missing from this build.";
        return KaijuAssets.Node == null ? "No game building to clone for weak spots." : null;
    }

    // The settings drawer and the anomaly menu must retire the previous encounter identically.
    public string Summon() => SpookBosses.Spawn(SpookBoss.Kaiju);

    private static Transform SummonEye() =>
        GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null ? aircraft.transform
            : Camera.main != null ? Camera.main.transform : null;

    internal string SummonReady()
    {
        KaijuAssets.EnsureRegistered();
        Transform eye = SummonEye();
        if (eye == null) return "No aircraft or camera to summon in front of.";
        Vector3 forward = eye.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        Vector3 at = (eye.position + forward * (settings.SummonDistanceKm.Value * 1000f)).ToGlobalPosition().AsVector3();
        gen++;
        brain = new KaijuBrain(gen, at, Quaternion.LookRotation(-forward).eulerAngles.y, EnemyHq(), settings);
        if (brain.Body == null)
        {
            brain = null;
            return "Could not build the kaiju; see the log.";
        }
        Broadcast();
        return "KAIJU rising " + settings.SummonDistanceKm.Value.ToString("0") + " km ahead.";
    }

    public string Dismiss()
    {
        if (brain == null) return "No kaiju.";
        if (GhostSide.RemoteClients()) KaijuNet.Send(new KaijuState { Gen = gen, Move = KaijuNet.Gone });
        brain.Despawn();
        if (brain.Body != null) UnityEngine.Object.Destroy(brain.Body.gameObject);
        brain = null;
        return "Kaiju dismissed.";
    }

    private void Broadcast()
    {
        if (!GhostSide.RemoteClients()) return;
        KaijuNet.Send(BuildState());
    }

    internal void OnPeerAuthenticated(Mirage.INetworkPlayer peer)
    {
        if (IsActive && brain != null && brain.Body != null && GameAccess.IsServer()) KaijuNet.SendTo(peer, BuildState());
    }

    private KaijuState BuildState()
    {
        KaijuBody body = brain.Body;
        Vector3 p = body.Position.AsVector3(), aim = body.Aim.AsVector3();
        return new KaijuState
        {
            Gen = gen, Move = (byte)body.Move, Stage = (byte)body.Stage, Combo = (byte)body.Combo,
            Heat = (byte)Mathf.RoundToInt(body.Heat), Held = (byte)body.Held,
            X = p.x, Y = p.y, Z = p.z, Lift = body.Lift, Yaw = body.Yaw, Speed = body.Speed, StageTime = body.StageTime,
            AimX = aim.x, AimY = aim.y, AimZ = aim.z, HasAim = body.HasAim,
            Broken = brain.Beast.Broken, Driver = brain.Driver, Waits = body.Waits,
        };
    }

    public void Receive(KaijuState s)
    {
        if (s.Move == KaijuNet.Gone)
        {
            if (remote != null && remote.Gen == s.Gen) ClearReplica();
            return;
        }
        if (!IsActive) return;
        KaijuAssets.EnsureRegistered();
        var at = new GlobalPosition(s.X, s.Y, s.Z);
        var move = (KaijuMove)s.Move;
        if (remote == null || remote.Gen != s.Gen)
        {
            if (remote != null) UnityEngine.Object.Destroy(remote.gameObject);
            remote = KaijuBody.Create(s.Gen, at, s.Yaw);
            if (remote == null) return;
            remote.Smooth = true;
            remote.Move = move;
            remote.SetBroken(s.Broken, quiet: true);
            if (move == KaijuMove.Rise)
            {
                SpookAudio.Play(SpookAudio.Wake, 1f);
                KaijuBrain.RadioCall("wake");
            }
        }
        // The host's brain raises the calls for the host alone, so a joined game raises them from what changed.
        KaijuBrain.ZoneCalls(remote.Broken, s.Broken);
        if (move != remote.Move && move == KaijuMove.Lance) KaijuBrain.RadioCall("laser");
        if (move != remote.Move && move == KaijuMove.Death) KaijuBrain.RadioCall("death");
        remote.SetBroken(s.Broken, quiet: false);
        remote.Position = at;
        remote.Lift = s.Lift;
        remote.Yaw = s.Yaw;
        remote.Speed = s.Speed;
        remote.Heat = s.Heat;
        remote.Held = s.Held;
        remote.Combo = s.Combo;
        remote.Driver = s.Driver;
        remote.Waits = s.Waits;
        remote.Aim = new GlobalPosition(s.AimX, s.AimY, s.AimZ);
        remote.HasAim = s.HasAim;
        if (move != remote.Move || (byte)remote.Stage != s.Stage || Mathf.Abs(remote.StageTime - s.StageTime) > 0.3f)
        {
            remote.Move = move;
            remote.Stage = (KaijuStage)s.Stage;
            remote.StageStart = Time.time - s.StageTime;
        }
    }

    internal static uint IdOf(NuclearOption.Networking.Player player) =>
        player != null && player.Identity != null ? player.Identity.NetId : 0;

    /// <summary>A player's order. The host applies it at once; a joined game sends it.</summary>
    internal string Command(NuclearOption.Networking.Player player, KaijuCommand c)
    {
        if (!GameAccess.IsServer())
        {
            KaijuNet.SendCommand(c);
            return null;
        }
        if (brain == null || brain.Body == null || c.Gen != gen) return "No kaiju.";
        uint id = IdOf(player);
        if (!c.Drive)
        {
            brain.Release(id);
            brain.Body.Driver = brain.Driver;
            return null;
        }
        string refused = brain.Drive(id, player != null ? player.HQ : null, new KaijuOrder
        {
            Yaw = c.Yaw, Throttle = c.Throttle, AimX = c.AimX, AimY = c.AimY, AimZ = c.AimZ,
            Gallop = c.Gallop, Hold = c.Hold, Move = (KaijuMove)c.Move,
        });
        brain.Body.Driver = brain.Driver;
        return refused;
    }

    // shortcut: Kaiju binds to opposing native HQ in multiplayer because SpookSide is single-player only; add networked boss faction when MP extra sides exist
    private static FactionHQ EnemyHq()
    {
        GameManager.GetLocalHQ(out FactionHQ mine);
        FactionHQ first = null;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null) continue;
            if (first == null) first = hq;
            if (hq != mine) return hq;
        }
        return first;
    }
}
