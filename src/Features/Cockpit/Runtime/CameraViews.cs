using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// The camera presets of the menu's VIEWS list, as one camera state of the game's own. It follows the pilot's aircraft the
/// whole time, so the HUD, the flight controls and the view key behave as in the game's outside views, and nothing here runs
/// unless a preset is up.
/// </summary>
internal sealed class CameraViews : CameraBaseState
{
    private const float LostHold = 2f, SpentHold = 2.5f, NextShotAfter = 1.5f, SeaClearance = 0.5f;
    private static readonly RaycastHit[] NoseHits = new RaycastHit[32];
    private static readonly List<Renderer> ScratchGlass = new List<Renderer>(8);
    private static readonly List<Renderer> ScratchCanopyRenderers = new List<Renderer>(4);

    private CameraViewKind kind;
    private bool running;
    private CameraBaseState back;
    private Aircraft aircraft;
    private float savedNear;

    // The airframe, measured once on the way in: its extents in a frame that rides on the cockpit part.
    private AirframeBox box;
    private Transform anchor;
    private Quaternion frameFix;
    private Vector3 pilotDirection;
    private float pilotHull;

    private GlobalPosition spot;
    private float spotAhead, lensFov;

    private Unit target;
    private Vector3 targetOffset;
    private bool hasOffset;
    private float lostFor;

    private Missile weapon;
    private float weaponFor, spentFor;

    // The last pose of a ground, enemy or weapon camera, kept while what it watched is gone.
    private GlobalPosition held;
    private float heldFov;

    public CameraViewKind Active => running ? kind : CameraViewKind.None;

    /// <summary>Why the enemy view cannot be taken now, or null.</summary>
    public static string EnemyBlock(Aircraft own)
    {
        Unit first = FirstTarget(own);
        if (first == null) return "NO TARGET";
        return Seen(first) ? null : "TARGET NOT SEEN";
    }

    /// <summary>The newest weapon of this aircraft still in flight, or null.</summary>
    public static Missile NewestWeapon(Aircraft own)
    {
        Missile newest = null;
        List<Unit> all = UnitRegistry.allUnits;
        for (int i = 0; own != null && all != null && i < all.Count; i++)
            if (all[i] is Missile m && m.owner == own && !m.disabled && (newest == null || m.timeSinceSpawn < newest.timeSinceSpawn))
                newest = m;
        return newest;
    }

    /// <summary>Takes a preset; the one already up gives the normal view back.</summary>
    public void Toggle(CameraViewKind wanted)
    {
        if (Active == wanted) { Exit(); return; }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || !GameManager.GetLocalAircraft(out Aircraft own) || !Flying(own)) return;
        Missile newest = wanted == CameraViewKind.Weapon ? NewestWeapon(own) : null;
        if (wanted == CameraViewKind.Weapon && newest == null) return;
        if (wanted == CameraViewKind.Enemy && EnemyBlock(own) != null) return;

        if (!running) back = cam.followingUnit == own ? cam.currentState : cam.cockpitState;
        if (cam.followingUnit != own) cam.SetFollowingUnit(own);
        aircraft = own;
        kind = wanted;
        weapon = newest;
        cam.SwitchState(this);
    }

    /// <summary>Back to the view the preset was taken from.</summary>
    public void Exit()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (!running || cam == null || cam.currentState != this) { running = false; return; }
        CameraBaseState state = back;
        back = null;
        // The cockpit reads its pilot from the followed aircraft, so it is only given back to that one.
        if (cam.followingUnit != aircraft || !Flying(aircraft)) state = cam.followingUnit != null ? cam.orbitState : cam.freeState;
        cam.SwitchState(state != null ? state : cam.cockpitState);
    }

    public void Reset()
    {
        Exit();
        Unhook();
        back = null;
        aircraft = null;
        anchor = null;
        target = null;
        weapon = null;
    }

    public override void EnterState(CameraStateManager cam)
    {
        running = true;
        savedNear = cam.mainCamera.nearClipPlane;
        cam.cameraPivot.SetParent(Datum.origin);
        cam.transform.SetParent(cam.cameraPivot);
        cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        CameraStateManager.cameraMode = CameraMode.orbit;
        FlightHud.EnableCanvas(false);
        hasOffset = false;
        target = null;
        lostFor = spentFor = weaponFor = lensFov = 0f;
        spotAhead = 0f;
        if (!Flying(aircraft)) return; // UpdateState hands the camera on

        bool afield = kind == CameraViewKind.Ground || kind == CameraViewKind.Enemy;
        cam.mainCamera.nearClipPlane = afield ? 0.5f : 0.15f;
        aircraft.SetDoppler(afield);
        aircraft.onRegisterMissile += OnLaunch;
        Measure();
        held = cam.transform.position.ToGlobalPosition();
        heldFov = cam.mainCamera.fieldOfView;
        Pose(cam, 0f);
    }

    // The game calls this twice when it changes who is followed.
    public override void LeaveState(CameraStateManager cam)
    {
        if (!running) return;
        running = false;
        cam.mainCamera.fieldOfView = cam.desiredFOV;
        if (savedNear > 0f) cam.mainCamera.nearClipPlane = savedNear;
        cam.cameraVelocity = Vector3.zero;
        Unhook();
        if (aircraft != null) aircraft.SetDoppler(true);
    }

    public override void UpdateState(CameraStateManager cam)
    {
        if (!Flying(aircraft) || cam.followingUnit != aircraft || anchor == null)
        {
            // Lost: never back into the cockpit of a wreck. The game's own eject and death switches follow on from here.
            back = null;
            bool dead = aircraft != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null && aircraft.pilots[0].dead;
            cam.SwitchState(cam.followingUnit != null && !dead ? cam.orbitState : cam.freeState);
            return;
        }
        Pose(cam, Time.deltaTime);
    }

    public override void FixedUpdateState(CameraStateManager cam) { }

    /// <summary>The game's view key.</summary>
    public override void ChangeState(CameraStateManager cam) => Exit();

    private static bool Flying(Aircraft a) =>
        GameAccess.IsLive(a) && a.cockpit != null && !a.cockpit.IsDetached() &&
        (a.pilots.Length == 0 || a.pilots[0] == null || !a.pilots[0].dead);

    private static Unit FirstTarget(Aircraft own)
    {
        List<Unit> list = own != null && own.weaponManager != null ? own.weaponManager.GetTargetList() : null;
        Unit first = list != null && list.Count > 0 ? list[0] : null;
        return first != null && !first.disabled ? first : null;
    }

    private static bool Seen(Unit unit) => !GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq.IsTargetPositionAccurate(unit, 100f);

    private void Unhook()
    {
        if (aircraft != null) aircraft.onRegisterMissile -= OnLaunch;
    }

    private void OnLaunch(Missile missile)
    {
        // A salvo would jump the camera several times a second: the one being watched keeps it for a moment.
        if (missile == null || (weapon != null && !weapon.disabled && weaponFor < NextShotAfter)) return;
        weapon = missile;
        weaponFor = spentFor = 0f;
        hasOffset = false;
    }

    /// <summary>Extents of everything drawn on the airframe, and where the pilot view can stand.</summary>
    private void Measure()
    {
        anchor = aircraft.cockpit.transform;
        frameFix = Quaternion.Inverse(anchor.rotation) * aircraft.transform.rotation;
        Quaternion toFrame = Quaternion.Inverse(aircraft.transform.rotation);
        Vector3 origin = anchor.position;
        Vector3 eyeWorld = aircraft.cockpitViewPoint != null ? aircraft.cockpitViewPoint.position : origin;
        Vector3 eye = toFrame * (eyeWorld - origin);

        Vector3 min = eye, max = eye, centre = aircraft.transform.position;
        // Half the longest side from the root, with room to spare: a paramotor's wing is a whole radius and a half up.
        float reach = aircraft.maxRadius * 1.5f + 4f;
        foreach (Renderer r in AircraftParts.Find<Renderer>(aircraft, inactive: false))
        {
            if (r == null || !r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            // Anything far out or bigger than the aircraft is an effect, not the airframe.
            Bounds drawn = r.bounds;
            if ((drawn.center - centre).magnitude > reach || drawn.extents.magnitude > reach * 1.5f) continue;
            Bounds local = r.localBounds;
            Transform t = r is SkinnedMeshRenderer skin && skin.rootBone != null ? skin.rootBone : r.transform;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
                    (i & 4) == 0 ? local.min.z : local.max.z);
                Vector3 p = toFrame * (t.TransformPoint(corner) - origin);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        box = new AirframeBox(min.ToVec3(), max.ToVec3(), eye.ToVec3());
        if (kind == CameraViewKind.Pilot) ClearTheNose(eyeWorld);
    }

    /// <summary>The flattest direction ahead of the helmet in which the camera gets past the airframe.</summary>
    private void ClearTheNose(Vector3 eye)
    {
        const float Probe = 14f;
        // Where there is a canopy its drawn glass decides: most have no collider (the camera sat behind the helicopter's), and the
        // gunship's hull colliders put it past the flight deck, in the dark inside the nose.
        ScratchGlass.Clear();
        foreach (Canopy canopy in AircraftParts.Find<Canopy>(aircraft))
        {
            if (canopy == null || canopy.ejectionTransform == null) continue;
            ScratchCanopyRenderers.Clear();
            canopy.ejectionTransform.GetComponentsInChildren(false, ScratchCanopyRenderers);
            for (int i = 0; i < ScratchCanopyRenderers.Count; i++)
            {
                Renderer cr = ScratchCanopyRenderers[i];
                if (cr != null) ScratchGlass.Add(cr);
            }
            ScratchCanopyRenderers.Clear();
        }
        Quaternion rot = anchor.rotation * frameFix;
        for (int step = 0; step < CameraViewMath.PilotSteps; step++)
        {
            pilotDirection = CameraViewMath.PilotDirection(step, box.Eye.X).ToUnity();
            Vector3 along = rot * pilotDirection, far = eye + along * Probe;
            pilotHull = 0f;
            if (ScratchGlass.Count == 0)
            {
                int hitCount = Physics.RaycastNonAlloc(far, -along, NoseHits, Probe, ~0, QueryTriggerInteraction.Ignore);
                for (int h = 0; h < hitCount; h++)
                {
                    RaycastHit hit = NoseHits[h];
                    if (AircraftParts.OwnerOf(hit.collider) == aircraft)
                        pilotHull = Mathf.Max(pilotHull, Probe - hit.distance);
                }
                System.Array.Clear(NoseHits, 0, hitCount);
            }
            for (int i = 0; i < ScratchGlass.Count; i++)
            {
                Renderer r = ScratchGlass[i];
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                Transform t = r is SkinnedMeshRenderer skin && skin.rootBone != null ? skin.rootBone : r.transform;
                // Cast back at the eye from far out: where the ray meets the box is where the glass ends.
                var ray = new Ray(t.InverseTransformPoint(far), t.InverseTransformVector(-along));
                if (r.localBounds.IntersectRay(ray, out float d))
                    pilotHull = Mathf.Max(pilotHull, Vector3.Dot(t.TransformPoint(ray.GetPoint(d)) - eye, along));
            }
            if (pilotHull + 0.4f <= CameraViewMath.PilotFarthest)
            {
                ScratchGlass.Clear();
                return;
            }
        }
        ScratchGlass.Clear();
    }

    private void Pose(CameraStateManager cam, float dt)
    {
        switch (kind)
        {
            case CameraViewKind.Ground: Ground(cam, dt); break;
            case CameraViewKind.Enemy: Enemy(cam, dt); break;
            case CameraViewKind.Weapon: Weapon(cam, dt); break;
            default: Mounted(cam); break;
        }
    }

    private Vector3 Velocity => aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;

    private Vector3 World(Vec3 local) => anchor.position + anchor.rotation * frameFix * local.ToUnity();

    private void Mounted(CameraStateManager cam)
    {
        ViewPose pose = kind == CameraViewKind.Pilot ? CameraViewMath.Pilot(box, pilotDirection.ToVec3(), pilotHull)
            : kind == CameraViewKind.Tail ? CameraViewMath.Tail(box)
            : kind == CameraViewKind.Wingtip ? CameraViewMath.Wingtip(box)
            : CameraViewMath.Belly(box);
        Vector3 at = World(pose.Position);
        // Parked, or skimming ground and water: stop short of what is in the way.
        Vector3 from = World(box.Eye);
        if (Physics.Linecast(from, at, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            at = hit.point + (from - at).normalized * 0.3f;
        at.y = Mathf.Max(at.y, Datum.LocalSeaY + SeaClearance);
        Vector3 up = anchor.rotation * frameFix * Vector3.up;
        Place(cam, at, Quaternion.LookRotation(World(pose.LookAt) - at, up), pose.Fov, Velocity);
    }

    private void Ground(CameraStateManager cam, float dt)
    {
        Vector3 aim = World(box.Center);
        if (spotAhead <= 0f || CameraViewMath.Passed(spot.ToLocalPosition().ToVec3(), aim.ToVec3(), Velocity.ToVec3(), spotAhead))
        {
            PickSpot(aim);
            lensFov = 0f;
        }
        Vector3 from = spot.ToLocalPosition();
        float wanted = CameraViewMath.LensFov(box.Size, Vector3.Distance(from, aim));
        lensFov = lensFov <= 0f ? wanted : Mathf.Lerp(lensFov, wanted, AvEase.DampFactor(4f, dt));
        Place(cam, from, Quaternion.LookRotation(aim - from, Vector3.up), lensFov, Vector3.zero);
    }

    /// <summary>A spot on the ground ahead and beside the path with a clear line to the aircraft.</summary>
    private void PickSpot(Vector3 aim)
    {
        Vector3 velocity = Velocity, heading = velocity.sqrMagnitude > 4f ? velocity : aircraft.transform.forward;
        float speed = new Vector2(velocity.x, velocity.z).magnitude;
        Vector3 best = aim;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            float side = attempt % 2 == 0 ? 1f : -1f, height = attempt < 2 ? 2f : attempt < 4 ? 15f : 40f;
            Vector3 flat = CameraViewMath.GroundSpot(aim.ToVec3(), heading.ToVec3(), speed, box.Size, side).ToUnity();
            best = new Vector3(flat.x, GroundUnder(flat) + height, flat.z);
            if (!Physics.Linecast(best, aim, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) break;
        }
        spot = best.ToGlobalPosition();
        spotAhead = CameraViewMath.Ahead(speed, box.Size);
    }

    private static float GroundUnder(Vector3 at)
    {
        float y = Datum.LocalSeaY;
        if (Physics.Raycast(new Vector3(at.x, Datum.LocalSeaY + 8000f, at.z), Vector3.down, out RaycastHit hit, 10000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            y = Mathf.Max(y, hit.point.y);
        return y;
    }

    private void Enemy(CameraStateManager cam, float dt)
    {
        Unit first = FirstTarget(aircraft);
        // A destroyed target is watched for a moment more; a newly picked one is taken at once.
        if (first != null && first != target && (target == null || !target.disabled))
        {
            target = first;
            hasOffset = false;
        }
        Vector3 own = World(box.Center);
        if (target == null || target.disabled || first == null || !Seen(target))
        {
            lostFor += dt;
            if (lostFor > LostHold)
            {
                lostFor = 0f;
                target = first != null && Seen(first) ? first : null;
                hasOffset = false;
                if (target == null) { Exit(); return; }
            }
            Hold(cam, own);
            return;
        }
        lostFor = 0f;
        Vector3 theirs = target.transform.position;
        Vec3 ownAt = own.ToVec3(), theirsAt = theirs.ToVec3();
        float fov = CameraViewMath.EnemyFov(box.Size * 0.5f, Vector3.Distance(own, theirs));
        Vector3 at = CameraViewMath.EnemyCamera(ownAt, theirsAt, target.maxRadius, fov).ToUnity();
        if (at.y < GroundUnder(at) + 2f)
        {
            at = CameraViewMath.EnemyCameraLow(ownAt, theirsAt, target.maxRadius, fov).ToUnity();
            at.y = Mathf.Max(at.y, GroundUnder(at) + 2f);
            fov = CameraViewMath.HoldBoth(at.ToVec3(), ownAt, theirsAt, fov);
        }
        // Eased as an offset from the target, so the camera never lags behind a fast one.
        targetOffset = hasOffset ? Vector3.Lerp(targetOffset, at - theirs, AvEase.DampFactor(5f, dt)) : at - theirs;
        hasOffset = true;
        at = theirs + targetOffset;
        Vector3 look = CameraViewMath.Between(at.ToVec3(), ownAt, theirsAt, fov).ToUnity();
        held = at.ToGlobalPosition();
        heldFov = fov;
        Place(cam, at, Quaternion.LookRotation(look - at, Vector3.up), fov, target.rb != null ? target.rb.linearVelocity : Vector3.zero);
    }

    private void Weapon(CameraStateManager cam, float dt)
    {
        if (weapon == null || weapon.disabled)
        {
            spentFor += dt;
            if (spentFor > SpentHold) Exit();
            return; // the camera stays where the weapon was last seen
        }
        weaponFor += dt;
        Vector3 position = weapon.transform.position;
        Vector3 velocity = weapon.rb != null ? weapon.rb.linearVelocity : Vector3.zero;
        Vector3 heading = velocity.sqrMagnitude > 25f ? velocity : weapon.transform.forward;
        ViewPose pose = CameraViewMath.Chase(position.ToVec3(), heading.ToVec3(), weapon.maxRadius, out Vec3 up);
        Vector3 offset = pose.Position.ToUnity() - position;
        targetOffset = hasOffset ? Vector3.Lerp(targetOffset, offset, AvEase.DampFactor(6f, dt)) : offset;
        hasOffset = true;
        Vector3 at = position + targetOffset;

        // Just released, the spot behind it is inside the launcher.
        Quaternion rot = anchor.rotation * frameFix;
        Vec3 inFrame = (Quaternion.Inverse(rot) * (at - anchor.position)).ToVec3();
        Vec3 clear = CameraViewMath.OutOfBox(box, inFrame, 0.5f);
        if (!clear.Equals(inFrame)) at = World(clear);
        at.y = Mathf.Max(at.y, GroundUnder(at) + 1f);

        Place(cam, at, Quaternion.LookRotation(pose.LookAt.ToUnity() - at, up.ToUnity()), pose.Fov, velocity);
        held = at.ToGlobalPosition();
        heldFov = pose.Fov;
    }

    /// <summary>The camera stays put and turns to the aircraft.</summary>
    private void Hold(CameraStateManager cam, Vector3 own)
    {
        Vector3 at = held.ToLocalPosition();
        Place(cam, at, Quaternion.LookRotation(own - at, Vector3.up), heldFov, Vector3.zero);
    }

    private static void Place(CameraStateManager cam, Vector3 position, Quaternion rotation, float fov, Vector3 velocity)
    {
        cam.cameraPivot.SetPositionAndRotation(position, rotation);
        cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        cam.mainCamera.fieldOfView = fov;
        cam.cameraVelocity = velocity;
    }
}
