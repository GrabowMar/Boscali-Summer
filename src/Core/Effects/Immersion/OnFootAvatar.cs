using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

// The pilot's body on foot: a capsule driven by WASD, Shift to sprint, Ctrl or C to crouch and Space to jump, with the feel
// from OnFootMotion; footsteps that follow the floor, a thud on landing and breath when winded. OnFootCamera reads its pose.
// Unit control walks with it in the field, the aircraft screen round the aircraft on the apron.
internal sealed class OnFootAvatar : MonoBehaviour
{
    private const float Height = 1.8f, CrouchHeight = 1.2f, Radius = .34f, CrouchRate = 6f, LostAfterFalling = 4f, HoldRate = 2.6f;
    private static readonly string[] SurfaceNames = { "snow", "wood", "metal", "dirt", "concrete" };

    private CharacterController body;
    private AudioSource feet, breath;
    private AudioClip[][] steps;
    private AudioClip landClip;
    private float vx, vz, vy, coyote, jumpBuffer, rested, airborne, fallPeak, stepPhase, crouchBlend;
    private bool winded, crouched;
    private Collider floorCollider;
    private Transform ride;
    private Vector3 rideAt;
    private OnFootSurface floor;
    private Vector3 footing;
    private int lastStep = -1;
    private Vector3 holdEye;            // seen from the parent, like footing
    private float holdBlend, holdFrom, holdYaw = float.NaN;

    internal float Yaw;
    internal float Pitch;
    // Set every frame by OnFootController before this Update: no menu, map, chat or text field holds the keyboard.
    internal bool InputFree;
    // Scripted input under the keys, x strafe and y forward, y past 1 sprints: sandbox tests, cut-scenes.
    internal Vector2 Steer;
    // Fall speed of the last landing; the camera takes it for its dip.
    internal float LandKick;

    internal float Stamina { get; private set; } = 1f;
    internal bool Winded => winded;
    internal bool Sprinting { get; private set; }
    internal bool Grounded { get; private set; }
    internal float Speed { get; private set; }
    internal float Strafe { get; private set; }
    internal float StepPhase => stepPhase;
    internal float Tall => body.height;
    internal float EyeHeight => Mathf.Lerp(OnFootMotion.EyeStand, OnFootMotion.EyeCrouch, crouchBlend);
    internal Vector3 Eye
    {
        get
        {
            Vector3 standing = transform.position + Vector3.up * EyeHeight;
            return holdBlend <= 0f ? standing : Vector3.Lerp(standing, transform.parent.TransformPoint(holdEye), Mathf.SmoothStep(0f, 1f, holdBlend));
        }
    }
    // On a seat or behind an eyepiece: the eyes are there, the body waits where it stood.
    internal bool Held { get; private set; }
    internal Vector3 Look => Quaternion.Euler(-Pitch, Yaw, 0f) * Vector3.forward;

    internal static OnFootAvatar Spawn(Transform parent, Vector3 at, float yaw, float step)
    {
        var go = new GameObject("BoscaliSummer.OnFoot");
        go.transform.SetParent(parent, false);
        go.transform.position = at;
        CharacterController controller = go.AddComponent<CharacterController>();
        controller.height = Height;
        controller.radius = Radius;
        controller.center = new Vector3(0f, Height * .5f, 0f);
        controller.stepOffset = step;
        controller.slopeLimit = 50f;
        controller.skinWidth = .04f;
        controller.minMoveDistance = 0f;
        OnFootAvatar avatar = go.AddComponent<OnFootAvatar>();
        avatar.body = controller;
        avatar.Yaw = yaw;
        avatar.footing = go.transform.localPosition;
        avatar.feet = avatar.NewSource(loop: false);
        avatar.breath = avatar.NewSource(loop: true);
        avatar.LoadClips();
        return avatar;
    }

    internal void Hold(Vector3 eye, float yaw)
    {
        Held = true;
        holdEye = transform.parent.InverseTransformPoint(eye);
        holdFrom = Yaw;
        holdYaw = yaw;
        vx = vz = vy = Speed = Strafe = 0f;
        jumpBuffer = 0f;
        Sprinting = false;
    }

    internal void Rise() => Held = false;

    // Out of sight and silent while the pilot is aboard a unit.
    internal void Park()
    {
        Rise();
        holdBlend = 0f;
        vx = vz = vy = 0f;
        jumpBuffer = 0f;
        if (breath != null)
        {
            breath.Stop();
            breath.volume = 0f;
        }
        gameObject.SetActive(false);
    }

    // Back on foot at a world point, looking along yaw.
    internal void Wake(Vector3 at, float yaw)
    {
        gameObject.SetActive(true);
        Place(at);
        Yaw = yaw;
        Pitch = 0f;
        Landed(0f);
    }

    internal void Place(Vector3 at)
    {
        Rise();
        holdBlend = 0f;
        body.enabled = false;
        transform.position = at;
        body.enabled = true;
        vx = vz = vy = 0f;
        airborne = fallPeak = 0f;
        footing = transform.localPosition;
    }

    // Moves the walker aside, up against walls but not through them.
    internal void Nudge(Vector3 by) => body.Move(by);

    private AudioSource NewSource(bool loop)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.volume = loop ? 0f : 1f;
        if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        return source;
    }

    private void LoadClips()
    {
        steps = new AudioClip[SurfaceNames.Length][];
        var found = new List<AudioClip>(4);
        for (int s = 0; s < SurfaceNames.Length; s++)
        {
            found.Clear();
            for (int i = 1; i <= 4; i++)
            {
                AudioClip clip = SfxClips.Get("onfoot-step-" + SurfaceNames[s] + "-" + i);
                if (clip != null) found.Add(clip);
            }
            steps[s] = found.ToArray();
        }
        landClip = SfxClips.Get("onfoot-land");
        breath.clip = SfxClips.Get("onfoot-breath");
    }

    private void Update()
    {
        if (body == null || !body.enabled) return;
        float dt = Mathf.Min(Time.deltaTime, .05f);
        if (dt <= 0f) return;

        float wx = Steer.x, wz = Mathf.Min(Steer.y, 1f);
        bool sprintKey = Steer.y > 1f, crouchKey = false;
        if (InputFree)
        {
            if (Input.GetKey(KeyCode.W)) wz += 1f;
            if (Input.GetKey(KeyCode.S)) wz -= 1f;
            if (Input.GetKey(KeyCode.D)) wx += 1f;
            if (Input.GetKey(KeyCode.A)) wx -= 1f;
            sprintKey |= Input.GetKey(KeyCode.LeftShift);
            crouchKey = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C);
            if (Input.GetKeyDown(KeyCode.Space)) jumpBuffer = OnFootMotion.JumpBufferSeconds;
        }
        jumpBuffer -= dt;
        if (Held && (wx != 0f || wz != 0f || jumpBuffer > 0f || crouchKey))
        {
            jumpBuffer = 0f;
            Rise();
        }
        holdBlend = Mathf.MoveTowards(holdBlend, Held ? 1f : 0f, dt * HoldRate);
        if (Held)
        {
            if (!float.IsNaN(holdYaw))
            {
                Yaw = Mathf.LerpAngle(holdFrom, holdYaw, holdBlend);
                Pitch = Mathf.MoveTowards(Pitch, 0f, dt * 90f);
                if (holdBlend >= 1f) holdYaw = float.NaN;       // from here on they look where they like
            }
            Stamina = OnFootMotion.Stamina(Stamina, false, ref rested, ref winded, dt);
            Breathe(dt);
            return;
        }
        Strafe = Mathf.MoveTowards(Strafe, wx, dt * 6f);

        if (crouchKey != crouched && (crouchKey || Headroom())) SetCrouch(crouchKey);
        crouchBlend = Mathf.MoveTowards(crouchBlend, crouched ? 1f : 0f, dt * CrouchRate);

        bool grounded = body.isGrounded;
        coyote = grounded ? OnFootMotion.CoyoteSeconds : coyote - dt;
        Sprinting = sprintKey && wz > 0f && !crouched && grounded && OnFootMotion.CanSprint(Stamina, winded);
        Stamina = OnFootMotion.Stamina(Stamina, Sprinting, ref rested, ref winded, dt);

        float speed = crouched ? OnFootMotion.CrouchSpeed : Sprinting ? OnFootMotion.SprintSpeed : OnFootMotion.WalkSpeed;
        Vector3 wish = Quaternion.Euler(0f, Yaw, 0f) * new Vector3(wx, 0f, wz);
        OnFootMotion.Accelerate(ref vx, ref vz, wish.x, wish.z, speed, grounded, dt);

        if (jumpBuffer > 0f && coyote > 0f && !crouched)
        {
            vy = OnFootMotion.JumpSpeed;
            jumpBuffer = coyote = 0f;
        }
        else if (grounded && vy <= 0f) vy = -2f; // pressed onto slopes and down steps
        else vy -= OnFootMotion.Gravity * (Scalar.Pull / Scalar.G) * dt;

        Ride();
        Vector3 before = transform.position;
        CollisionFlags hit = body.Move(new Vector3(vx, vy, vz) * dt);
        if ((hit & CollisionFlags.Above) != 0 && vy > 0f) vy = 0f;
        Vector3 moved = transform.position - before;
        // What the walls let through is the real velocity: no speed builds up against them.
        vx = moved.x / dt;
        vz = moved.z / dt;
        Speed = new Vector2(vx, vz).magnitude;

        Grounded = body.isGrounded;
        if (!Grounded)
        {
            airborne += dt;
            fallPeak = Mathf.Max(fallPeak, -vy);
            if (airborne > LostAfterFalling) Place(transform.parent != null ? transform.parent.TransformPoint(footing) : footing);
        }
        else
        {
            if (airborne > .2f) Landed(fallPeak);
            airborne = fallPeak = 0f;
            footing = transform.localPosition;
            float stride = crouched ? OnFootMotion.CrouchStride : Sprinting ? OnFootMotion.SprintStride : OnFootMotion.WalkStride;
            if (OnFootMotion.Step(ref stepPhase, new Vector2(moved.x, moved.z).magnitude, stride))
                PlayStep(crouched ? .22f : Sprinting ? .6f : .42f);
        }
        Breathe(dt);
    }

    // Carried along by a floor that moves, such as a lift. Measured beside the walker, so an origin shift moves neither.
    private void Ride()
    {
        Transform on = Grounded && floorCollider != null ? floorCollider.transform : null;
        Vector3 at = on != null ? transform.parent.InverseTransformPoint(on.position) : default;
        if (on != null && on == ride && at != rideAt) body.Move(transform.parent.TransformVector(at - rideAt));
        ride = on;
        rideAt = at;
    }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (hit.normal.y < .55f || hit.collider == floorCollider) return;
        floorCollider = hit.collider;
        Renderer look = hit.collider.GetComponent<Renderer>();
        string name = look != null && look.sharedMaterial != null ? look.sharedMaterial.name
            : hit.collider.sharedMaterial != null ? hit.collider.sharedMaterial.name : null;
        floor = OnFootMotion.Surface(name, hit.collider.sharedMaterial == GameAssets.i.terrainMaterial);
    }

    private bool Headroom() =>
        !Physics.SphereCast(transform.position + Vector3.up * (CrouchHeight - Radius), Radius * .9f, Vector3.up, out _,
            Height - CrouchHeight + .05f, ~0, QueryTriggerInteraction.Ignore);

    private void SetCrouch(bool on)
    {
        crouched = on;
        body.height = on ? CrouchHeight : Height;
        body.center = new Vector3(0f, body.height * .5f, 0f);
    }

    private void Landed(float speed)
    {
        LandKick = speed;
        if (speed > 3.5f && landClip != null)
        {
            feet.pitch = Random.Range(.94f, 1.04f);
            feet.PlayOneShot(landClip, Mathf.Clamp01(.35f + speed * .06f));
        }
        else if (speed > 0f) PlayStep(.5f);
    }

    private void PlayStep(float volume)
    {
        AudioClip[] set = steps != null ? steps[(int)floor] : null;
        if (set == null || set.Length == 0) return;
        int pick = Random.Range(0, set.Length);
        if (set.Length > 1 && pick == lastStep) pick = (pick + 1) % set.Length;
        lastStep = pick;
        if (set[pick] == null) return;
        feet.pitch = Random.Range(.92f, 1.08f);
        feet.PlayOneShot(set[pick], volume);
    }

    // Heard once the bar is half gone, loudest when winded.
    private void Breathe(float dt)
    {
        if (breath == null || breath.clip == null) return;
        float want = winded ? .55f : Stamina < .5f ? (.5f - Stamina) * .9f : 0f;
        breath.volume = Mathf.MoveTowards(breath.volume, want, dt * .5f);
        if (breath.volume > .01f)
        {
            if (!breath.isPlaying) breath.Play();
        }
        else if (breath.isPlaying) breath.Stop();
    }
}
