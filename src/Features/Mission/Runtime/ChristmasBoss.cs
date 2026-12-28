using System;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Presentation;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// The Christmas anomaly, host and single player only: Santa's sleigh flies a slow orbit; shot down, Santa himself
// comes for the pilot; caught, the pilot wakes on foot at the North Pole (unit control's walk), boards the MW-9 in the
// workshop bay and holds off Santa's elves round after round. Out of the mech the elves hunt the pilot instead; the
// release key on foot, a caught pilot or a lost mech send the pilot back to the aircraft.
internal static class ChristmasBoss
{
    internal const string Name = ChristmasRules.Title;
    internal const string CueBells = "xmas-bells", CueHoHo = "xmas-hoho", CueChase = "xmas-chase";
    internal const string CueGiggle = "xmas-giggle", CuePop = "xmas-pop", CueBell = "xmas-bell";
    internal const string CueHeal = "xmas-heal", CueAmmo = "xmas-ammo";
    private const string SleighKey = "COIN";
    // ArtLinger outlasts the farewell overlay (7 s).
    private const float WreckSeconds = 8f, LostSeconds = 5f, ArtLinger = 8f;

    public static event Action Contained;

    internal static ChristmasStage Stage { get; private set; }
    internal static Aircraft Sleigh { get; private set; }
    internal static bool Alive => Stage != ChristmasStage.Off;
    internal static bool HasWreck => wreck != null;
    internal static bool UsesGhostSide => Sleigh != null || wreck != null;
    internal static bool FliesOnRails(Aircraft aircraft) => aircraft != null && aircraft == Sleigh && !aircraft.disabled;

    private static Aircraft wreck;
    private static float wreckGoneAt, stageAt, lostSince;
    private static bool darkening, containedThisRun;
    private static int serial;
    private static GlobalPosition orbitCenter;
    private static float orbitAngle, cruiseAltitude, groundAt, nextGroundProbe, sleighStrength;
    private static float releaseAt = -1f;
    private static ChristmasOverlay overlay;

    // The donor airframe only carries the sleigh: any stock light aircraft will do.
    private static AircraftDefinition Donor()
    {
        if (Encyclopedia.Lookup == null) return null;
        if (Encyclopedia.Lookup.TryGetValue(SleighKey, out UnitDefinition unit) && unit is AircraftDefinition coin && coin.unitPrefab != null) return coin;
        foreach (UnitDefinition any in Encyclopedia.Lookup.Values)
            if (any is AircraftDefinition aircraft && aircraft.unitPrefab != null && aircraft.aircraftParameters != null && aircraft.aircraftParameters.takeoffSpeed > 20f)
                return aircraft;
        return null;
    }

    public static string CannotSpawn()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (GhostSide.RemoteClients()) return Name + ": SINGLE PLAYER ONLY FOR NOW";
        if (HellDimension.Inside) return HellGate.SealedMessage;
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)) return Name + ": GET AIRBORNE FIRST";
        return Donor() == null ? Name + ": NO SLEIGH AIRFRAME" : null;
    }

    public static string Spawn()
    {
        string why = CannotSpawn();
        if (why != null) return why;
        if (Alive || HasWreck) Dismiss();
        FactionHQ ghost = GhostSide.Ensure();
        if (ghost == null) return Name + ": NO GHOST SIDE";
        GameManager.GetLocalAircraft(out Aircraft host);
        AircraftDefinition donor = Donor();

        Vector3 ahead = MissionUnitOps.Flat(host.transform.forward);
        Vector3 center = host.transform.position + ahead * 4000f;
        orbitCenter = center.ToGlobalPosition();
        orbitAngle = Mathf.Atan2(ahead.z, ahead.x);
        Vector3 at = center + ahead * ChristmasRules.SleighOrbit;
        cruiseAltitude = Mathf.Max(host.transform.position.y, Datum.LocalSeaY + 600f);
        groundAt = ProbeGround(at);
        at.y = Mathf.Max(cruiseAltitude, groundAt + ChristmasRules.SleighFloor);
        Vector3 tangent = new Vector3(-Mathf.Sin(orbitAngle), 0f, Mathf.Cos(orbitAngle));

        MissionUnitOps.DefaultLoadout(donor, out Loadout loadout, out _);
        Aircraft sleigh = MissionUnitOps.SpawnAi(donor, ghost, "SANTA-" + ++serial, "SANTA'S SLEIGH", loadout, at,
            Quaternion.LookRotation(tangent, Vector3.up), tangent * ChristmasRules.SleighSpeed);
        if (sleigh == null)
        {
            GhostSide.ReleaseIfIdle();
            return Name + ": SPAWN FAILED";
        }
        Sleigh = sleigh;
        sleighStrength = Strength(sleigh);
        SetStage(ChristmasStage.Sleigh);
        containedThisRun = false;
        releaseAt = -1f;
        Dress(sleigh);
        Plugin.Logger.LogInfo("[Christmas] sleigh " + sleigh.UniqueName + " on " + ghost.faction.factionName + ".");
        FallenAce.Announce("SANTA'S SLEIGH INBOUND");
        Taunt("arrive", "HO. HO. HO. SOMEONE HAS BEEN NAUGHTY.");
        return "SANTA'S SLEIGH INBOUND";
    }

    public static string Dismiss()
    {
        bool was = Alive;
        if (!was && !HasWreck) return "NO BOSS";
        EndRun(returnPilot: true, null);
        return was ? Name + " DISMISSED" : "NO BOSS";
    }

    // Scene teardown: drop everything without moving the pilot (the scene is going away).
    internal static void ForgetAll()
    {
        Sleigh = null;
        wreck = null;
        SantaChase.End();
        ElfSwarm.Clear();
        OnFootState.End();
        NorthPole.Leave(false);
        DestroyOverlay();
        SleighTeam.Clear();
        Stage = ChristmasStage.Off;
        releaseAt = -1f;
        ChristmasArt.Release();
    }

    internal static void EndRun(bool returnPilot, string farewell)
    {
        ChristmasStage was = Stage;
        Stage = ChristmasStage.Off;
        SantaChase.End();
        ElfSwarm.Clear();
        if (Sleigh != null) Despawn(Sleigh);
        Sleigh = null;
        if (wreck != null) Despawn(wreck);
        wreck = null;
        SleighTeam.Clear();
        releaseAt = Time.time + ArtLinger;

        bool inside = NorthPole.Inside;
        Aircraft home = NorthPole.Traveller;
        if (inside && NorthPole.Mech != null && UnitControlState.ControlledUnit == NorthPole.Mech) UnitControlState.ReleaseControl("North Pole closed");
        bool walked = OnFootState.Active;
        OnFootState.End();
        if (inside)
        {
            NorthPole.Leave(returnPilot);
            if (returnPilot && walked && home != null && !home.disabled) ReturnCamera(home);
            if (overlay != null)
            {
                overlay.Gloom(0f);
                overlay.Veil(Color.black, 0f, 2.2f, from: 1f);
                overlay.Prompt("");
                if (farewell != null) overlay.Banner(Name, farewell, 6f);
                Object.Destroy(overlay.gameObject, 7f);
                overlay = null;
            }
        }
        else if (farewell != null) FallenAce.Announce(Name + ": " + farewell);
        DestroyOverlay();
        GhostSide.ReleaseIfIdle();
        if (was != ChristmasStage.Off) Plugin.Logger.LogInfo("[Christmas] run ended at " + was + (farewell != null ? ": " + farewell : "."));
    }

    // The anomaly's art and cues stay loaded for the next run only briefly: released once a run has been over a while.
    internal static void ReleaseWhenIdle(float now)
    {
        if (releaseAt < 0f || now < releaseAt) return;
        releaseAt = -1f;
        if (!Alive && !HasWreck && ChristmasArt.Loaded) ChristmasArt.Release();
    }

    // Server only, every frame from ChristmasDirector.
    internal static void Frame(float now, float dt)
    {
        SleighTeam.Frame(now, dt, Sleigh != null ? Hull(Sleigh) : 0f);
        if (wreck != null && now >= wreckGoneAt)
        {
            Despawn(wreck);
            wreck = null;
            GhostSide.ReleaseIfIdle();
        }
        switch (Stage)
        {
            case ChristmasStage.Sleigh: SleighFrame(now); break;
            case ChristmasStage.Chase: ChaseFrame(now, dt); break;
            case ChristmasStage.Caught: CaughtFrame(now, dt); break;
            case ChristmasStage.Workshop: WorkshopFrame(now); break;
            case ChristmasStage.Defense: DefenseFrame(now, dt); break;
        }
    }

    private static void SetStage(ChristmasStage stage)
    {
        Stage = stage;
        stageAt = Time.time;
    }

    private static void SleighFrame(float now)
    {
        Aircraft sleigh = Sleigh;
        if (sleigh == null)
        {
            Plugin.Logger.LogWarning("[Christmas] the sleigh vanished (not by a kill); the anomaly is gone.");
            EndRun(returnPilot: false, null);
            return;
        }
        float hull = Hull(sleigh);
        if (!sleigh.disabled && ChristmasRules.SleighDown(hull)) sleigh.DisableUnit();
        if (!sleigh.disabled) return;
        Plugin.Logger.LogInfo("[Christmas] sleigh down: hull " + Mathf.RoundToInt(hull * 100f) + "%, " + Detached(sleigh) + " part(s) off, pilot "
            + (sleigh.pilots != null && sleigh.pilots.Length > 0 && sleigh.pilots[0] != null && sleigh.pilots[0].dead ? "dead." : "alive."));
        FallenAce.Announce("SANTA'S SLEIGH DOWN");
        Taunt("down", "YOU SHOT SANTA. NOW HE IS COMING DOWN YOUR CHIMNEY.");
        wreck = sleigh;
        wreckGoneAt = now + WreckSeconds;
        Sleigh = null;
        SleighTeam.BreakFree(sleigh.rb != null ? sleigh.rb.linearVelocity : Vector3.zero, now);
        SantaChase.Begin(sleigh.transform.position + Vector3.up * 20f, now);
        SpookAudio.Play(CueHoHo, .6f);
        lostSince = -1f;
        SetStage(ChristmasStage.Chase);
    }

    private static void ChaseFrame(float now, float dt)
    {
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true))
        {
            if (lostSince < 0f) lostSince = now;
            if (now - lostSince > LostSeconds) EndRun(returnPilot: false, "HE LOST YOU");
            return;
        }
        lostSince = -1f;
        bool taken = Approach(now, dt, host);
        if (!taken) return;
        darkening = false;
        SetStage(ChristmasStage.Caught);
    }

    // One frame of the face coming in, the light at the edge of sight going with it. True once it has the pilot.
    private static bool Approach(float now, float dt, Aircraft host)
    {
        float speed = host.rb != null ? host.rb.linearVelocity.magnitude : 0f;
        bool taken = SantaChase.Step(now, dt, host.transform, speed, WorldEffectCamera.Main);
        if (!SantaChase.Looming) return taken;
        if (overlay == null) overlay = ChristmasOverlay.Create();
        overlay.Gloom(SantaChase.Nearness * SantaChase.Nearness);
        return taken;
    }

    private static void CaughtFrame(float now, float dt)
    {
        float t = now - stageAt;
        bool flying = GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true);
        if (flying) Approach(now, dt, host);
        if (!darkening && t >= ChristmasRules.TakenSeconds - ChristmasRules.BlackoutSeconds)
        {
            darkening = true;
            overlay.Veil(Color.black, 1f, ChristmasRules.BlackoutSeconds);
        }
        if (t < ChristmasRules.TakenSeconds) return;
        SantaChase.End();
        if (!flying || !NorthPole.Enter(host))
        {
            EndRun(returnPilot: false, "HE LET YOU GO");
            return;
        }
        var walk = new OnFootStart(NorthPole.World(NorthPole.WalkerStart), NorthPole.Root.eulerAngles.y, NorthPole.Root, "LEAVE THE NORTH POLE",
            () => EndRun(returnPilot: true, "YOU WALKED OUT"));
        if (!OnFootState.Begin(walk))
        {
            EndRun(returnPilot: true, "HE LET YOU GO");
            return;
        }
        DynamicMap.EnableCanvas(false);
        SpookAudio.Play(CueBell, .5f);
        overlay.Gloom(0f);
        overlay.Veil(Color.black, 0f, 4f);
        overlay.Banner("NORTH POLE", UnitControlState.Available
            ? "FIND THE " + MechName + " IN THE WORKSHOP BAY"
            : "TURN UNIT CONTROL ON TO BOARD THE " + MechName, 6f);
        SetStage(ChristmasStage.Workshop);
    }

    private static void Banner(string head, string sub, float seconds)
    {
        if (overlay != null) overlay.Banner(head, sub, seconds);
    }

    private static void Prompt(string text)
    {
        if (overlay != null) overlay.Prompt(text);
    }

    private static string MechName => NorthPole.MechIsStand ? "STAND-IN" : "MW-9";

    private static void WorkshopFrame(float now)
    {
        if (NorthPole.Mech == null || NorthPole.Mech.disabled)
        {
            EndRun(returnPilot: true, "THE WORKSHOP WENT DARK");
            return;
        }
        if (UnitControlState.IsPossessing && UnitControlState.ControlledUnit == NorthPole.Mech) StartDefense(now);
        else if (!OnFootState.Active && !UnitControlState.IsTransitioning) EndRun(returnPilot: true, null);
    }

    private static void StartDefense(float now)
    {
        Prompt("");
        NorthPole.OpenBay();
        NorthPole.WakeBenches();
        ElfSwarm.Begin(now);
        Banner("THE ELVES ARE AWAKE", "HOLD THE WORKSHOP", 5f);
        Taunt("defense", "MY HELPERS WOULD LIKE A WORD.");
        SetStage(ChristmasStage.Defense);
    }

    private static void DefenseFrame(float now, float dt)
    {
        Unit mech = NorthPole.Mech;
        bool aboard = UnitControlState.IsTransitioning || UnitControlState.IsPossessing && UnitControlState.ControlledUnit == mech;
        bool walking = OnFootState.Walking;
        if (mech == null || mech.disabled || !aboard && !walking)
        {
            EndRun(returnPilot: true, mech == null || mech.disabled ? "THE ELVES GOT IN  ·  " + Held() : Held());
            return;
        }
        if (ElfSwarm.Frame(now, dt, mech, walking, OnFootState.Feet))
        {
            SpookAudio.Play(CueGiggle, .7f);
            EndRun(returnPilot: true, "THE ELVES GOT YOU  ·  " + Held());
            return;
        }
        if (ElfSwarm.Integrity <= 0f)
        {
            ElfSwarm.Clear();
            Wreck(mech);
            return;
        }
        string status = (walking ? "ON FOOT  ·  " : "") + (ElfSwarm.Resting
            ? "NEXT ROUND IN " + Mathf.CeilToInt(ElfSwarm.RestLeft(now)) + " S  ·  INTEGRITY " + Mathf.CeilToInt(ElfSwarm.Integrity) + "%"
            : "ROUND " + ElfSwarm.Round + (ElfSwarm.GiantUp ? "  ·  " + Name + " " + Mathf.CeilToInt(ElfSwarm.GiantHealth * 100f) + "%" : "")
                + "  ·  ELVES " + ElfSwarm.Remaining + "  ·  INTEGRITY " + Mathf.CeilToInt(ElfSwarm.Integrity) + "%");
        Prompt(status);
    }

    private static string Held() =>
        ElfSwarm.Cleared > 0 ? "YOU HELD " + ElfSwarm.Cleared + (ElfSwarm.Cleared == 1 ? " ROUND" : " ROUNDS") : "NOT ONE ROUND HELD";

    internal static void OnRoundStarted(int round, int elves)
    {
        SpookAudio.Play(CueBell, .9f);
        Banner("ROUND " + round, elves + " ELVES  ·  " + RoundWarning(round), 3.5f);
        if (round == ChristmasRules.ContainRound) Taunt("round", "STILL HERE? THE NICE LIST IS SHORTER THAN YOU THINK.");
    }

    // What each written round brings; later rounds only say when he is on his way.
    private static string RoundWarning(int round) => round switch
    {
        2 => "THE BLUE ONES THROW",
        3 => "SOME OF THEM GREW",
        4 => "HE IS COMING",
        5 => "WATCH THE RED ONES",
        6 => "THE BIG ONES SKIPPED BREAKFAST",
        7 => "THEY ARE BEHIND YOU TOO",
        8 => "HE IS BACK, AND CROSS",
        _ => ChristmasRules.GiantInRound(round) ? "HE IS COMING" : "HOLD THE WORKSHOP"
    };

    internal static void OnPickup(PickupKind kind)
    {
        bool health = kind == PickupKind.Health;
        SpookAudio.Play(health ? CueHeal : CueAmmo, .8f);
        if (overlay != null) overlay.Flash(health ? new Color(.2f, 1f, .4f, .5f) : new Color(1f, .68f, .12f, .5f));
    }

    internal static void OnGiantRises()
    {
        Banner(Name, "HE CAME FOR YOU HIMSELF", 4f);
        Taunt("giant", "YOU'VE BEEN VERY, VERY NAUGHTY.");
    }

    internal static void OnGiantFell()
    {
        Banner(Name + " IS DOWN", "THE ELVES ARE STILL COMING", 4f);
        if (ElfSwarm.Round < ChristmasRules.ContainRound) Taunt("warmup", "THAT WAS MY WARM-UP.");
        else Taunt("fell", "I'LL BE BACK NEXT YEAR.");
    }

    internal static void OnRoundCleared(int round)
    {
        SpookAudio.Play(CueBell, .9f);
        SpookConfig settings = SpookBosses.Settings;
        if (settings?.ChristmasBestRound != null && round > settings.ChristmasBestRound.Value) settings.ChristmasBestRound.Value = round;
        if (!containedThisRun && ChristmasRules.Contained(round))
        {
            containedThisRun = true;
            Banner("SANTA CONTAINED", "ROUND " + round + " HELD. KEEP GOING FOR YOUR BEST.", 5f);
            try { Contained?.Invoke(); }
            catch (Exception e) { Plugin.Logger.LogError("[Christmas] contained listener: " + e); }
            return;
        }
        Banner("ROUND " + round + " CLEARED", "ELF COFFEE BREAK", 4f);
    }

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        title = detail = null;
        bar = -1f;
        tone = HudTone.Caution;
        switch (Stage)
        {
            case ChristmasStage.Sleigh:
                Aircraft sleigh = Sleigh;
                if (sleigh == null || sleigh.disabled) return false;
                float hull = Hull(sleigh);
                title = "SANTA'S SLEIGH";
                detail = "HULL " + Mathf.RoundToInt(hull * 100f) + "%" + Range(sleigh.transform.position);
                bar = hull;
                return true;
            case ChristmasStage.Chase:
            case ChristmasStage.Caught:
                title = SantaChase.Looming ? "HE IS HERE" : "HE SEES YOU";
                detail = SantaChase.Looming ? "" : "RUN" + (float.IsInfinity(SantaChase.Distance) ? "" : " · " + (SantaChase.Distance / 1000f).ToString("0.0") + " KM");
                bar = float.IsInfinity(SantaChase.Distance) ? 1f : Mathf.Clamp01(SantaChase.Distance / ChristmasRules.ChaseStartDistance);
                tone = HudTone.Warning;
                return true;
            case ChristmasStage.Workshop:
                title = "NORTH POLE";
                detail = "BOARD THE " + MechName;
                tone = HudTone.Info;
                return true;
            case ChristmasStage.Defense when ElfSwarm.GiantUp:
                title = Name;
                detail = "ROUND " + ElfSwarm.Round + " · INTEGRITY " + Mathf.CeilToInt(ElfSwarm.Integrity) + "%";
                bar = ElfSwarm.GiantHealth;
                tone = HudTone.Warning;
                return true;
            case ChristmasStage.Defense:
                title = "ROUND " + Mathf.Max(1, ElfSwarm.Round);
                detail = "ELVES " + ElfSwarm.Remaining + " · INTEGRITY " + Mathf.CeilToInt(ElfSwarm.Integrity) + "%";
                bar = ElfSwarm.Integrity / ChristmasRules.MechIntegrity;
                tone = bar < .35f ? HudTone.Warning : HudTone.Caution;
                return true;
            default:
                return false;
        }
    }

    // Telemetry for the menu card.
    internal static string Telemetry()
    {
        switch (Stage)
        {
            case ChristmasStage.Sleigh: return Sleigh != null ? "SLEIGH · HULL " + Mathf.RoundToInt(Hull(Sleigh) * 100f) + "%" + Range(Sleigh.transform.position) : "SLEIGH";
            case ChristmasStage.Chase: return "CHASE · " + (float.IsInfinity(SantaChase.Distance) ? "" : (SantaChase.Distance / 1000f).ToString("0.0") + " KM");
            case ChristmasStage.Caught: return "CAUGHT";
            case ChristmasStage.Workshop: return "NORTH POLE · ON FOOT";
            case ChristmasStage.Defense: return "ROUND " + Mathf.Max(1, ElfSwarm.Round) + " · INTEGRITY " + Mathf.CeilToInt(ElfSwarm.Integrity) + "%";
            default: return null;
        }
    }

    private static string Range(Vector3 at) =>
        GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)
            ? " · " + (Vector3.Distance(host.transform.position, at) / 1000f).ToString("0.0") + " KM"
            : "";

    private static float Hull(Aircraft sleigh) => ChristmasRules.Hull(Strength(sleigh), sleighStrength);

    internal static float SleighHull => Sleigh != null ? Hull(Sleigh) : -1f;

    private static int Detached(Aircraft aircraft)
    {
        int off = 0;
        if (aircraft.partLookup != null)
            foreach (UnitPart part in aircraft.partLookup)
                if (part != null && part.IsDetached()) off++;
        return off;
    }

    // Hit points left in the parts still attached.
    private static float Strength(Aircraft aircraft)
    {
        float sum = 0f;
        if (aircraft.partLookup == null) return sum;
        foreach (UnitPart part in aircraft.partLookup)
            if (part != null && !part.IsDetached()) sum += Mathf.Max(0f, part.hitPoints);
        return sum;
    }

    // Server physics step: the sleigh rides its orbit on rails while it still flies; once shot down physics has it.
    internal static void FlySleigh(float dt)
    {
        Aircraft sleigh = Sleigh;
        if (Stage != ChristmasStage.Sleigh || sleigh == null || sleigh.disabled || sleigh.rb == null) return;
        if (sleigh.pilots != null && sleigh.pilots.Length > 0 && sleigh.pilots[0] != null && sleigh.pilots[0].currentState != null)
            sleigh.pilots[0].SwitchState(null);
        sleigh.GetInputs().throttle = .8f;

        orbitAngle += ChristmasRules.SleighSpeed / ChristmasRules.SleighOrbit * dt;
        Vector3 radial = new Vector3(Mathf.Cos(orbitAngle), 0f, Mathf.Sin(orbitAngle));
        Vector3 tangent = new Vector3(-radial.z, 0f, radial.x);
        Vector3 target = orbitCenter.ToLocalPosition() + radial * ChristmasRules.SleighOrbit;
        float now = Time.time;
        if (now >= nextGroundProbe)
        {
            nextGroundProbe = now + .5f;
            groundAt = ProbeGround(sleigh.transform.position + tangent * 600f);
        }
        target.y = Mathf.Max(cruiseAltitude, groundAt + ChristmasRules.SleighFloor) + Mathf.Sin(now * .35f) * 35f;

        Vector3 desired = Vector3.ClampMagnitude(tangent * ChristmasRules.SleighSpeed + (target - sleigh.transform.position) * .35f, ChristmasRules.SleighSpeed * 1.5f);
        // Eased, not snapped: the AI pilot dies of any one-step jump above 20 g (Pilot.TakeGForceDamage).
        Vector3 velocity = Vector3.MoveTowards(sleigh.rb.linearVelocity, desired, ChristmasRules.SleighMaxAccel * dt);
        sleigh.rb.linearVelocity = velocity;
        sleigh.rb.angularVelocity = Vector3.zero;
        sleigh.rb.MoveRotation(Quaternion.LookRotation(velocity, Vector3.up) * Quaternion.Euler(0f, 0f, -12f));
    }

    private static float ProbeGround(Vector3 at) =>
        Physics.Raycast(at + Vector3.up * 6000f, Vector3.down, out RaycastHit hit, 14000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
            ? Mathf.Max(hit.point.y, Datum.LocalSeaY)
            : Datum.LocalSeaY;

    // Hides the donor airframe under Santa's team and swaps its engine noise for bells.
    private static void Dress(Aircraft sleigh)
    {
        foreach (Renderer r in sleigh.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
        foreach (AudioSource source in sleigh.GetComponentsInChildren<AudioSource>(true)) source.mute = true;
        SleighTeam.Dress(sleigh, SfxClips.Get(CueBells));
    }

    private static void Wreck(Unit mech)
    {
        if (mech.partLookup == null) return;
        foreach (UnitPart part in mech.partLookup)
            if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, 1e6f, PersistentID.None);
    }

    private static void ReturnCamera(Aircraft home)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return;
        cam.SetFollowingUnit(home);
        cam.SwitchState(cam.cockpitState);
        FlightHud.EnableCanvas(true);
        DynamicMap.EnableCanvas(true);
    }

    private static void DestroyOverlay()
    {
        if (overlay != null) Object.Destroy(overlay.gameObject);
        overlay = null;
    }

    private static void Despawn(Aircraft aircraft)
    {
        try { MissionUnitOps.DespawnUnit(aircraft); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Christmas] despawn: " + e.Message); }
    }

    internal static void Taunt(string key, string text)
    {
        if (!ChatterBus.Active) return;
        ChatterBus.Say(ChatterBus.Station(ChatterNet.Enemy, Name), "spook:xmas:" + key, SpookText.Glitch(text, serial * 13 + key.Length, 0.08f),
            ChatterPriority.Tactical);
    }
}

/// <summary>
/// Drives the Santa event on the host each frame: flies the sleigh, runs the North Pole, sends taunts on the radio, and
/// ends it all when another player joins.
/// </summary>
internal sealed class ChristmasDirector : ITickRunner, IFixedTickRunner, ISceneService
{
    private const int MaxConsecutiveErrors = 3;

    private static readonly string[] Chatter =
    {
        "YOU BETTER WATCH OUT.",
        "I SEE YOU WHEN YOU'RE SLEEPING.",
        "I KNOW WHEN YOU'RE AWAKE.",
        "THE LIST HAS YOUR NAME ON IT. TWICE."
    };

    private float nextSecond, nextTaunt;
    private int taunts, errorCount;

    public void ResetForScene()
    {
        ChristmasBoss.ForgetAll();
        nextSecond = nextTaunt = 0f;
        taunts = errorCount = 0;
    }

    internal static void Dispose() => ChristmasBoss.ForgetAll();

    public void Tick(float dt)
    {
        if (!GameAccess.IsServer()) return;
        ChristmasBoss.ReleaseWhenIdle(Time.time);
        if ((ChristmasBoss.Alive || ChristmasBoss.HasWreck) && GhostSide.RemoteClients())
        {
            ChristmasBoss.EndRun(returnPilot: true, "A PLAYER JOINED (SINGLE PLAYER ONLY FOR NOW)");
            FallenAce.Announce("SANTA LEFT: A PLAYER JOINED");
            return;
        }
        if (!ChristmasBoss.Alive && !ChristmasBoss.HasWreck) return;
        try
        {
            float now = Time.time;
            float frameDt = Time.deltaTime;
            ChristmasBoss.Frame(now, frameDt);
            NorthPole.Frame(now, frameDt);
            if (ChristmasBoss.Stage == ChristmasStage.Sleigh && now >= nextSecond)
            {
                nextSecond = now + 1f;
                StepSecond(now);
            }
            errorCount = 0;
        }
        catch (Exception e)
        {
            errorCount++;
            if (errorCount == 1) Plugin.Logger.LogError("[Christmas] director: " + e);
            if (errorCount < MaxConsecutiveErrors) return;
            Plugin.Logger.LogError("[Christmas] director failed repeatedly; ending the anomaly.");
            errorCount = 0;
            ChristmasBoss.EndRun(returnPilot: true, null);
        }
    }

    public void FixedTick(float fixedDt)
    {
        if (!GameAccess.IsServer()) return;
        try { ChristmasBoss.FlySleigh(fixedDt); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Christmas] sleigh flight: " + e.Message); }
    }

    private void StepSecond(float now)
    {
        Aircraft sleigh = ChristmasBoss.Sleigh;
        if (sleigh == null || sleigh.disabled) return;
        FactionHQ own = sleigh.NetworkHQ;
        if (GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)) MissionUnitOps.FeedTracking(own, host);
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            if (hq != null && hq != own) MissionUnitOps.FeedTracking(hq, sleigh);
        if (nextTaunt == 0f) nextTaunt = now + 20f;
        else if (now >= nextTaunt)
        {
            nextTaunt = now + UnityEngine.Random.Range(30f, 50f);
            ChristmasBoss.Taunt("taunt" + taunts % Chatter.Length, Chatter[taunts++ % Chatter.Length]);
        }
    }
}
