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
    private byte gen, lastAction = KaijuNet.Gone;
    private int replicaBroken;
    private bool replicaThroat;
    private float nextSend, lastElapsed;

    public KaijuBrain Brain => brain;
    public KaijuBody Body => brain != null ? brain.Body : remote;
    public bool IsActive => settings != null && settings.Enabled.Value &&
        (SpookBosses.Settings == null || SpookBosses.Settings.Enabled.Value) &&
        MissionProfile.AllowsModule("kaiju") && MissionProfile.AllowsModule("spooktober");
    public bool Dead => Body != null && Body.Action == KaijuAction.Death;
    public int Generation => Body != null ? Body.Gen : -1;
    public event Action Defeated;

    public void Configure(KaijuConfig kaijuSettings)
    {
        settings = kaijuSettings;
        settings.Summon = Summon;
        settings.Dismiss = Dismiss;
        settings.Defeated += OnDefeated;
        KaijuBody.SpotScaleSetting = () => settings.WeakSpotScale.Value;
        Instance = this;
    }

    private void OnDefeated() => Defeated?.Invoke();

    public void Dispose()
    {
        ResetForScene();
        if (settings != null)
        {
            settings.Defeated -= OnDefeated;
            settings.Summon = settings.Dismiss = null;
            settings = null;
        }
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
        nextSend = 0f;
    }

    private void ClearReplica()
    {
        if (remote != null) UnityEngine.Object.Destroy(remote.gameObject);
        remote = null;
        KaijuNet.ClearPendingSpikes();
        lastAction = KaijuNet.Gone;
        replicaThroat = false;
        lastElapsed = 0f;
    }

    public void Tick(float dt)
    {
        if (!IsActive)
        {
            if (remote != null) ClearReplica();
            if (brain != null) Dismiss();
            return;
        }
        KaijuAssets.EnsureRegistered();
        KaijuNet.FlushPendingSpikes();
        if (brain == null)
        {
            if (remote != null) ReplicaRadio();
            return;
        }
        if (!GameAccess.IsServer() || !MissionManager.IsRunning)
        {
            Dismiss();
            return;
        }
        brain.Tick(Time.deltaTime);
        if (brain.Finished)
        {
            Dismiss();
            return;
        }
        if (Time.time < nextSend) return;
        nextSend = Time.time + 0.1f;
        Broadcast();
    }

    // The host's brain raises the calls for the host alone, so a joined game raises them from what its copy shows.
    private void ReplicaRadio()
    {
        bool throat = false;
        for (int i = 0; i < KaijuRig.Spots.Length; i++)
            throat |= KaijuRig.Spots[i].Kind == Weakspot.Throat && remote.Alive(i);
        // With the heart gone the kaiju is dead and every node despawns: that is not a throat kill.
        if (replicaThroat && !throat && !remote.Dead(KaijuRig.HeartIndex)) KaijuBrain.RadioCall("throat");
        replicaThroat = throat;
        int broken = remote.Broken, total = KaijuRig.Spots.Length - 1;
        if (broken <= replicaBroken) return; // only ever rises; a new copy counts its spots a frame late
        if (replicaBroken * 2 < total && broken * 2 >= total) KaijuBrain.RadioCall("rage");
        if (replicaBroken < KaijuRules.HeartGuard && broken >= KaijuRules.HeartGuard) KaijuBrain.RadioCall("heart");
        replicaBroken = broken;
    }

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        KaijuDirector dir = Instance;
        KaijuBody body = dir != null ? dir.Body : null;
        if (dir == null || !dir.IsActive || body == null || dir.Dead)
        {
            title = null;
            detail = null;
            bar = -1f;
            tone = HudTone.Info;
            return false;
        }
        int broken = body.Broken;
        int guard = KaijuRules.HeartGuard;
        bool heartOpen = broken >= guard;
        title = "KAIJU";
        if (heartOpen)
        {
            float heartHp = 1f;
            Building heart = body.Nodes != null && KaijuRig.HeartIndex < body.Nodes.Length ? body.Nodes[KaijuRig.HeartIndex] : null;
            if (heart != null && !heart.disabled)
            {
                List<UnitPart> parts = heart.GetAllParts();
                if (parts != null && parts.Count > 0 && parts[0] != null)
                    heartHp = Mathf.Clamp01(parts[0].hitPoints / 100f);
            }
            else if (heart != null && heart.disabled)
            {
                heartHp = 0f;
            }
            bar = heartHp;
            detail = "HEART EXPOSED · " + Mathf.RoundToInt(heartHp * 100f) + "%";
            tone = HudTone.Warning;
        }
        else
        {
            int remaining = Mathf.Max(0, guard - broken);
            bar = Mathf.Clamp01(remaining / (float)guard);
            bool raging = body.Nodes != null && broken * 2 >= body.Nodes.Length - 1;
            detail = (raging ? "ENRAGED · " : "") + broken + "/" + guard + " WEAKSPOTS";
            tone = raging ? HudTone.Warning : HudTone.Caution;
        }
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
        if (GhostSide.RemoteClients()) KaijuNet.Send(new KaijuState { Gen = gen, Action = KaijuNet.Gone });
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
            Gen = gen, Action = (byte)body.Action,
            WalkPlayback = (byte)Mathf.Clamp(Mathf.RoundToInt(body.WalkPlayback * 100f), 0, 255),
            X = p.x, Y = p.y, Z = p.z, Yaw = body.Yaw,
            Elapsed = Time.time - body.ActionStart, AimX = aim.x, AimY = aim.y, AimZ = aim.z, HasAim = body.HasAim,
            Destroyed = body.DestroyedMask,
        };
    }

    public void Receive(KaijuState s)
    {
        if (s.Action == KaijuNet.Gone)
        {
            if (remote != null && remote.Gen == s.Gen) ClearReplica();
            return;
        }
        if (!IsActive) return;
        var at = new GlobalPosition(s.X, s.Y, s.Z);
        if (remote == null || remote.Gen != s.Gen)
        {
            if (remote != null) UnityEngine.Object.Destroy(remote.gameObject);
            remote = KaijuBody.Create(s.Gen, at, s.Yaw);
            if (remote == null) return;
            remote.MarkDestroyed(s.Destroyed);
            replicaBroken = 0;
            for (int i = 0; i < KaijuRig.Spots.Length; i++)
                if (i != KaijuRig.HeartIndex && (s.Destroyed & (1u << i)) != 0) replicaBroken++;
            replicaThroat = false;
            remote.Smooth = true;
            lastAction = KaijuNet.Gone;
            if (s.Action == (byte)KaijuAction.Rise)
            {
                SpookAudio.Play(SpookAudio.Wake, 1f);
                KaijuBrain.RadioCall("wake");
            }
        }
        remote.Position = at;
        remote.Yaw = s.Yaw;
        remote.Aim = new GlobalPosition(s.AimX, s.AimY, s.AimZ);
        remote.HasAim = s.HasAim;
        remote.WalkPlayback = Mathf.Clamp(s.WalkPlayback / 100f, 0.2f, 2.5f);
        if (s.Action != lastAction || s.Elapsed + 0.05f < lastElapsed)
        {
            remote.PendingSeekElapsed = s.Elapsed;
            remote.Action = (KaijuAction)s.Action;
            remote.ActionStart = Time.time - s.Elapsed;
        }
        if (s.Action != lastAction && s.Action == (byte)KaijuAction.LaserCharge) KaijuBrain.RadioCall("laser");
        if (s.Action != lastAction && s.Action == (byte)KaijuAction.Death) KaijuBrain.RadioCall("death");
        lastAction = s.Action;
        lastElapsed = s.Elapsed;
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
