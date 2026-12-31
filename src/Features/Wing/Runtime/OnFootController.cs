using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime;

// Runs a walk on foot for UnitControlService: the avatar, its camera and HUD; the thing in reach the use key would work or the
// unit it would board; boarding hides the avatar, and releasing that unit puts the pilot back on foot beside it.
// shortcut: local only, the avatar is no networked unit; make it one when walks run in multiplayer.
internal sealed class OnFootController : OnFootState.IHandler
{
    private const float Reach = 3.2f, ScanSeconds = .1f, ThingCone = .8f, WallSlack = .35f;
    private static readonly Collider[] nearby = new Collider[96];
    private readonly List<Unit> seen = new List<Unit>(8);

    private OnFootStart start;
    private OnFootAvatar avatar;
    private OnFootCamera view;
    private OnFootHud hud;
    private OnFootThing thing;
    private Unit boarded;
    private Vector3 boardedAt;
    private float boardedYaw, nextScan;
    private string rise;            // what ends the hold the walker is in

    public bool Active => avatar != null;
    public bool Walking => avatar != null && avatar.gameObject.activeSelf;
    public Vector3 Feet => avatar != null ? avatar.transform.position : Vector3.zero;
    public bool Held => Walking && avatar.Held;

    // The unit the use key would board, and what it says about it.
    internal Unit Focus { get; private set; }
    internal string FocusPrompt { get; private set; } = string.Empty;
    private string focusDetail;
    internal OnFootAvatar Avatar => avatar;

    public bool Begin(in OnFootStart walk)
    {
        End();
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return false;
        start = walk;
        avatar = OnFootAvatar.Spawn(walk.Parent != null ? walk.Parent : Datum.origin, walk.Position, walk.Yaw, walk.Step);
        view = new OnFootCamera(avatar);
        hud = OnFootHud.Create(walk.LeaveLabel);
        cam.SwitchState(view);
        CameraStateManager.onFollowingUnitSet.Invoke(null);     // shuts the read-out of the unit an outside camera followed
        hud.Blink();
        return true;
    }

    public void Hold(in OnFootHold hold)
    {
        if (!Walking) return;
        rise = hold.Rise;
        avatar.Hold(hold.Eye, hold.Yaw);
        view.Lens = hold.Fov;
        nextScan = 0f;
        if (hold.Fov > 0f) hud.Blink();
    }

    public void Blink(float seconds)
    {
        if (hud != null) hud.Blink(seconds);
    }

    public void End()
    {
        if (hud != null) Object.Destroy(hud.gameObject);
        if (avatar != null) Object.Destroy(avatar.gameObject);
        hud = null;
        avatar = null;
        view = null;
        boarded = null;
        thing = null;
        Focus = null;
        FocusPrompt = string.Empty;
        focusDetail = null;
        start = default;
    }

    // Every frame from UnitControlService, ahead of its unit-control gates: walking works with unit control off,
    // boarding does not.
    internal void Tick(UnitControlService service, bool inputFree, KeyCode useKey, KeyCode leaveKey)
    {
        if (avatar == null) return;
        bool walking = Walking;
        avatar.InputFree = walking && inputFree;
        if (view.Lens > 0f && !avatar.Held)
        {
            view.Lens = 0f;
            hud.Blink();
        }
        hud.Frame(walking, avatar.Stamina, avatar.Winded, FocusPrompt, focusDetail, view.Lens > 0f);
        if (!walking) return;

        // Nothing else may take the pilot's eyes while walking (Switch View, a death camera, the map's follow).
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.currentState != view && !service.IsTransitioning) cam.SwitchState(view);

        float now = Time.unscaledTime;
        if (now >= nextScan)
        {
            nextScan = now + ScanSeconds;
            Scan(service);
        }
        if (!inputFree) return;
        if (Input.GetKeyDown(leaveKey))
        {
            Leave();
            return;
        }
        if (Input.GetKeyDown(useKey)) Use(service);
    }

    // The leave key: whatever the walk's owner does to end it.
    internal void Leave() => start.Leave?.Invoke();

    // The use key: work the thing in focus, or board the unit.
    internal bool Use(UnitControlService service)
    {
        if (thing != null)
        {
            nextScan = 0f;
            thing.Use();
            return true;
        }
        if (avatar.Held)
        {
            nextScan = 0f;
            avatar.Rise();
            return true;
        }
        Unit unit = Focus;
        return unit != null && !unit.disabled && service.RequestPossess(unit);
    }

    // From BeginSurfacePossession while walking: the pilot climbs in.
    internal void Board(Unit unit)
    {
        if (avatar == null) return;
        boarded = unit;
        boardedAt = avatar.transform.localPosition;
        boardedYaw = avatar.Yaw;
        thing = null;
        Focus = null;
        FocusPrompt = string.Empty;
        avatar.Park();
        hud.Blink();
    }

    // From ReleaseControl: back on foot beside the unit climbed into, or where the pilot stood when the released unit was
    // taken over some other way (the map, F5).
    internal void Dismount(Unit released)
    {
        if (avatar == null) return;
        Transform parent = avatar.transform.parent;
        Vector3 at = parent != null ? parent.TransformPoint(boardedAt) : boardedAt;
        float yaw = boardedYaw;
        if (released != null && released == boarded && !released.disabled) Beside(released, ref at, ref yaw);
        boarded = null;
        avatar.Wake(at, yaw);
        hud.Blink();
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null) cam.SwitchState(view);
    }

    // For tests and owners: put the walker somewhere, looking along yaw.
    internal void Teleport(Vector3 at, float yaw)
    {
        if (!Walking) return;
        avatar.Place(at);
        avatar.Yaw = yaw;
        nextScan = 0f;
    }

    // The first clear spot beside the unit (right, left, behind, ahead), walking out from its middle, on the ground.
    private static void Beside(Unit unit, ref Vector3 at, ref float yaw)
    {
        Transform t = unit.transform;
        Vector3[] sides = { t.right, -t.right, -t.forward, t.forward };
        float far = Mathf.Max(unit.maxRadius, 2f) + 1.5f;
        foreach (Vector3 side in sides)
        {
            Vector3 flat = Vector3.ProjectOnPlane(side, Vector3.up).normalized;
            for (float d = 1.5f; d <= far; d += .75f)
            {
                Vector3 spot = t.position + flat * d;
                if (!Physics.Raycast(spot + Vector3.up * 2.5f, Vector3.down, out RaycastHit ground, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (AircraftParts.OwnerOf(ground.collider) == unit) continue;
                Vector3 feet = ground.point + Vector3.up * .05f;
                if (Physics.CheckCapsule(feet + Vector3.up * .45f, feet + Vector3.up * 1.4f, .36f, ~0, QueryTriggerInteraction.Ignore)) continue;
                at = feet;
                Vector3 back = t.position - feet;
                yaw = Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg;
                return;
            }
        }
    }

    // What the pilot in reach of it faces most squarely: a thing to use, or a unit to take over.
    private void Scan(UnitControlService service)
    {
        Unit was = Focus;
        Focus = null;
        Vector3 eye = avatar.Eye, look = avatar.Look;
        int count = Physics.OverlapSphereNonAlloc(eye, Reach, nearby, ~0, QueryTriggerInteraction.Ignore);
        seen.Clear();
        float best = 0f;
        UnitControlKind kind = UnitControlKind.None;
        for (int i = 0; i < count; i++)
        {
            Collider c = nearby[i];
            if (c == null) continue;
            Unit unit = c.GetComponentInParent<Unit>();
            if (unit == null || unit.disabled || unit == start.Aboard || seen.Contains(unit)) continue;
            seen.Add(unit);
            Vector3 to = unit.transform.position - eye;
            to.y *= .25f; // tall units: the bearing counts, not how far up their middle is
            float facing = Vector3.Dot(look, to.normalized);
            if (facing <= best) continue;
            if (!service.TryGetMapAction(unit, out UnitControlAction action) || action.IsRelease || action.Kind == UnitControlKind.Aircraft) continue;
            best = facing;
            Focus = unit;
            kind = action.Kind;
        }
        OnFootThing before = thing;
        string prompt = FocusPrompt;
        thing = null;
        focusDetail = null;
        foreach (OnFootThing t in OnFootState.Things)
        {
            if (t.At == null) continue;
            Vector3 to = t.At.position - eye;
            float facing = Vector3.Dot(look, to.normalized);
            if (to.magnitude > t.Reach || facing <= Mathf.Max(best, ThingCone)) continue;
            if (Physics.Linecast(eye, t.At.position - to.normalized * WallSlack, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) continue;
            string label = t.Label();
            if (label == null) continue;
            best = facing;
            thing = t;
            FocusPrompt = label;
        }
        if (thing != null)
        {
            Focus = null;
            focusDetail = thing.Detail?.Invoke();
            return;
        }
        if (avatar.Held)
        {
            Focus = null;
            FocusPrompt = rise;
            return;
        }
        if (Focus == was && before == null && prompt != rise) return;
        FocusPrompt = Focus == null ? string.Empty
            : (kind == UnitControlKind.Emplacement ? "MAN  " : "BOARD  ") + (string.IsNullOrEmpty(Focus.unitName) ? "UNIT" : Focus.unitName.ToUpperInvariant());
    }
}
