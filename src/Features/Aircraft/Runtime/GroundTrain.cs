using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Jobs;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The armoured train's cars and the track it lays under them. To the game the unit is one vehicle that sits on the front bogie
// of the first car. Every peer records the way of that bogie (TrainWay) and stands the cars on it; whoever did not see the train
// come is told its way (TrainNet). On the peer that drives it the bogie also turns the way a train can (TrainHelm). Runs before
// the camera, which may ride on the locomotive.
[DefaultExecutionOrder(-50)]
internal sealed class GroundTrain : MonoBehaviour
{
    internal const float RailM = 0.45f;  // our rails over the ground, on their ballast
    private const float CouplingM = 1f;  // over the rails
    private const float MostYawDeg = 21f, MostPitchDeg = 6f; // of a bogie under its car; 20 in a curve of TrainHelm.TightestM
    private const float RayUpM = 4f, RayDownM = 8f;
    private const float WheelGain = 0.5f, SpinGain = 0.2f; // of the game's steering: input = gain * wheel - gain * turn rate
    private const int BlindFrames = 120;
    private static readonly Vector3 Ballast = new Vector3(3.6f, 2.4f, 7.9f); // the body turns like a box of this size round its root

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private float railBelow;             // the root
    [SerializeField] private Transform[] cars, couplers;
    [SerializeField] private Transform[] bogies;          // front and rear of every car in turn
    [SerializeField] private Mesh[] panels;               // from bent to the left over straight to bent to the right
    [SerializeField] private Material trackMaterial;
    [SerializeField] private Renderer head, tail;         // while the game draws one of them, it draws the train
    [SerializeField] private Transform[] parts;           // what the wreck's pieces stand for ..
    [SerializeField] private int[] pieces;                // .. and which of its children they are

    internal static readonly List<GroundTrain> All = new List<GroundTrain>();

    private readonly TrainWay way = new TrainWay();
    private readonly TrainHelm helm = new TrainHelm();
    private readonly TrainRailLock railLock = new TrainRailLock();
    private readonly TrainStand[] stands = new TrainStand[TrainCar.All.Length];
    private Func<Vec3, float> railHeight;
    private GlobalPosition anchor;                        // the way is recorded from here: the world's origin moves
    private Vector3 frame, lastAt, lastAhead;
    private Vec3 at, ahead;
    private bool apart, gliding, gone;
    private float wheel, weighed;
    private int blind;                                    // frames in a row that the steering could not be read in
    private GroundTrackBed bed;
    private GameObject remains;
    private Transform wreck;

    internal static void Attach(GroundBuild build, Transform[] cars, string trackArt)
    {
        GroundTrain train = build.Prefab.AddComponent<GroundTrain>();
        train.vehicle = build.Vehicle;
        train.body = build.Prefab.GetComponent<Rigidbody>();
        train.railBelow = build.Spec.RideHeightM - RailM;
        train.cars = cars;
        train.bogies = new Transform[cars.Length * 2];
        train.couplers = new Transform[cars.Length - 1];
        for (int i = 0; i < cars.Length; i++)
        {
            train.bogies[2 * i] = build.Node("bogie" + (i + 1) + "_F");
            train.bogies[2 * i + 1] = build.Node("bogie" + (i + 1) + "_R");
            if (i < train.couplers.Length) train.couplers[i] = build.Node("coupler" + (i + 1));
        }
        train.head = cars[0].GetComponent<Renderer>(); // unit control hides the car its player looks out of: never both
        train.tail = cars[cars.Length - 1].GetComponent<Renderer>();
        train.panels = GroundArt.TrackPanels(trackArt, build.Vehicle, out train.trackMaterial);
        train.SortWreck(build);
    }

    private void OnEnable()
    {
        apart = false;
        All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
        helm.LetGo();
        railLock.Reset();
        if (bed != null) bed.Hide();
    }

    private void OnDestroy()
    {
        if (bed != null) bed.Destroy();
        if (remains != null) Destroy(remains);
    }

    // ---- standing on the way ----

    private void LateUpdate()
    {
        if (!apart) KeepApart();
        frame = anchor.ToLocalPosition();
        Vector3 local = transform.position - transform.up * railBelow - frame, forward = transform.forward;
        bool jumped = way.Laid == 0 || (local - lastAt).sqrMagnitude > TrainWay.JumpM * TrainWay.JumpM;
        bool moved = jumped || (local - lastAt).sqrMagnitude > 1e-8f || (forward - lastAhead).sqrMagnitude > 1e-10f || railLock.IsBlending;
        if (jumped)
        {
            railLock.Reset();
            anchor = (local + frame).ToGlobalPosition();
            frame = anchor.ToLocalPosition();
            local = Vector3.zero;
            EvaluateRail(local, forward, Time.deltaTime, immediate: true, out Vec3 railAt, out Vec3 railAhead);
            Take(local, forward, railAt, railAhead);
            way.Lay(at, ahead, railHeight ??= RailHeight);
        }
        else if (moved)
        {
            EvaluateRail(local, forward, Time.deltaTime, immediate: OnShow, out Vec3 railAt, out Vec3 railAhead);
            Take(local, forward, railAt, railAhead);
            way.Lags = !vehicle.LocalSim; // elsewhere its heading is smoothed
            if (OnShow) way.Lay(at, ahead, railHeight);
            else way.Step(at, ahead, railHeight);
        }

        if (moved)
        {
            way.Stand(stands);
            for (int i = 0; i < cars.Length; i++)
                cars[i].SetPositionAndRotation(frame + stands[i].Middle.ToUnity(), Quaternion.LookRotation(stands[i].Forward.ToUnity(), Vector3.up));
            if (!GameManager.IsHeadless && (Shows(head) || Shows(tail)) && NearCamera(600f)) PoseGear();
        }
        if (gone) return;
        if (vehicle.disabled && !Shows(head) && !Shows(tail))
        {
            gone = true; // the game has left the wreck in its place, our track with it
            if (bed != null) bed.Hide();
            return;
        }
        LayTrack(moved);
        if (vehicle.disabled) PoseWreck();
    }

    private static bool Shows(Renderer car) => car != null && car.enabled && car.gameObject.activeInHierarchy;

    private bool NearCamera(float maxDistance)
    {
        CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
        Transform camTf = camMgr != null && camMgr.mainCamera != null ? camMgr.mainCamera.transform
            : (Camera.main != null ? Camera.main.transform : null);
        return camTf == null || (camTf.position - transform.position).sqrMagnitude <= maxDistance * maxDistance;
    }

    // Where it is put down by hand or turned on a stand it has not come from anywhere.
    private static bool OnShow => GameManager.gameState == GameState.Editor || GameManager.gameState == GameState.Encyclopedia;

    private void EvaluateRail(Vector3 rawLocal, Vector3 rawForward, float dt, bool immediate, out Vec3 railAt, out Vec3 railAhead)
    {
        Vec3 localVec = rawLocal.ToVec3();
        Vec3 fwdVec = rawForward.ToVec3();
        if (!MapRailState.HasRails)
        {
            if (railLock.Locked || railLock.SnapBlend > 0f) railLock.Reset();
            railAt = localVec;
            railAhead = fwdVec;
            return;
        }
        var globalPos = new Vec3(anchor.x + localVec.X, anchor.y + localVec.Y, anchor.z + localVec.Z);
        bool hasSample = MapRailState.TrySample(globalPos, fwdVec, railLock.SearchRadiusM, out MapRailSample sample);
        Vec3 snappedGlobal = railLock.Update(globalPos, fwdVec, hasSample, in sample, dt, immediate, out railAhead);
        railAt = new Vec3(snappedGlobal.X - anchor.x, snappedGlobal.Y - anchor.y, snappedGlobal.Z - anchor.z);
    }

    private void Take(Vector3 local, Vector3 forward, Vec3 railAt, Vec3 railAhead)
    {
        lastAt = local;
        lastAhead = forward;
        at = railAt;
        ahead = railAhead;
    }

    internal uint Id => vehicle.persistentID.Id;

    // For peers that did not see it come: where it has been, from the front bogie on backwards, in the world.
    internal bool TellWay(Vec3[] places)
    {
        if (way.Laid == 0 || vehicle.disabled) return false;
        way.Tail(places);
        GlobalPosition from = anchor + places[0].ToUnity();
        var first = new Vec3(from.x, from.y, from.z);
        for (int i = places.Length - 1; i >= 0; i--) places[i] = first + (places[i] - places[0]);
        return true;
    }

    internal void HearWay(Vec3[] places)
    {
        if (way.Laid == 0 || vehicle.disabled) return;
        frame = anchor.ToLocalPosition();
        for (int i = 0; i < places.Length; i++)
            places[i] = (new GlobalPosition(places[i].X, places[i].Y, places[i].Z) - anchor).ToVec3();
        if (way.Retrace(places, ahead, railHeight)) lastAhead = Vector3.zero; // the cars stand elsewhere now
    }

    // How high our rails would lie at this place: on a permanent map rail, on the ground there, or level where there is none.
    private float RailHeight(Vec3 place)
    {
        if (MapRailState.HasRails)
        {
            var global = new Vec3(anchor.x + place.X, anchor.y + place.Y, anchor.z + place.Z);
            if (MapRailState.TryHeight(global, TrainRailLock.SnapExitM, out float railheadY))
                return railheadY - anchor.y;
        }
        Vector3 from = frame + place.ToUnity() + Vector3.up * RayUpM;
        return Physics.Raycast(from, Vector3.down, out RaycastHit hit, RayUpM + RayDownM, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
            ? hit.point.y - frame.y + RailM : place.Y;
    }

    // The bogies follow the rails under their cars, and every drawbar reaches from its car to the next one's pin.
    private void PoseGear()
    {
        for (int i = 0; i < bogies.Length; i++)
        {
            if (bogies[i] == null) continue;
            int car = i / 2;
            float stand = i % 2 == 0 ? stands[car].Front : stands[car].Rear, half = TrainCar.All[car].Axles;
            Vector3 along = cars[car].InverseTransformDirection((way.Behind(stand - half) - way.Behind(stand + half)).ToUnity());
            float yaw = Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg, pitch = Mathf.Atan2(along.y, along.z) * Mathf.Rad2Deg;
            bogies[i].localRotation = Quaternion.Euler(-Mathf.Clamp(pitch, -MostPitchDeg, MostPitchDeg), Mathf.Clamp(yaw, -MostYawDeg, MostYawDeg), 0f);
        }
        for (int i = 0; i < couplers.Length; i++)
        {
            if (couplers[i] == null) continue;
            Vector3 pin = cars[i + 1].TransformPoint(0f, CouplingM, TrainCar.All[i + 1].Pin);
            couplers[i].rotation = Quaternion.LookRotation(couplers[i].position - pin, cars[i].up);
        }
    }

    private void LayTrack(bool moved)
    {
        if (railLock.SuppressTrackBed)
        {
            if (bed != null && !bed.Hidden) bed.Hide();
            return;
        }
        if (bed == null)
        {
            if (panels == null || panels.Length == 0 || GameManager.IsHeadless || Datum.origin == null) return;
            bed = new GroundTrackBed(trackMaterial, gameObject.layer);
        }
        if (moved || bed.Hidden) bed.Lay(way, frame, panels);
    }

    // The first car is part of the unit's own body and the others are not: in a tight curve the game would push it off them.
    // Not in OnEnable: colliders further down the hierarchy wake up after it.
    private void KeepApart()
    {
        apart = true;
        Collider[] first = cars[0].GetComponentsInChildren<Collider>(true);
        for (int i = 1; i < cars.Length; i++)
            foreach (Collider other in cars[i].GetComponentsInChildren<Collider>(true))
                foreach (Collider own in first)
                    Physics.IgnoreCollision(own, other);
    }

    // ---- driving ----

    // What the AI or a player wants of it. Not read in the physics step: the game's vehicle jobs may run just then.
    private void Update()
    {
        if (!vehicle.LocalSim || vehicle.disabled || !vehicle.JobFields.IsCreated) return;
        if (Ptr<GroundVehicleFields>.JobRunningSafety)
        {
            if (++blind == BlindFrames) ModLog.WarnOnce("AT86.Wheel", "The game's vehicle jobs never pause between frames: the AT-86 cannot be steered.");
            return;
        }
        blind = 0;
        ref GroundVehicleFields fields = ref vehicle.JobFields.Ref();
        gliding = fields.stationaryTime < 0f; // far from every player the war moves it along by itself
        wheel = (fields.inputs.steering + SpinGain * fields.angularVelocity.y) / WheelGain;
    }

    private void FixedUpdate()
    {
        if (!vehicle.LocalSim || vehicle.disabled || body.isKinematic || way.Laid == 0)
        {
            helm.LetGo();
            return;
        }
        Weigh();
        if (gliding)
        {
            helm.LetGo();
            return;
        }
        Vector3 spin = body.angularVelocity;
        float speed = Vector3.Dot(body.linearVelocity, transform.forward);
        float steer = wheel;
        if (railLock.Locked && MapRailState.HasRails && speed >= -0.2f)
        {
            GlobalPosition gp = (transform.position - transform.up * railBelow).ToGlobalPosition();
            Vec3 fwd = transform.forward.ToVec3();
            if (MapRailState.TrySample(new Vec3(gp.x, gp.y, gp.z), fwd, TrainRailLock.SnapExitM, out MapRailSample railSample))
                steer = TrainRailLock.GuideWheel(wheel, speed, fwd, in railSample, helm.LimitDegPerS(speed));
        }
        float rate = helm.Hold(steer, speed, at, ahead, way, Time.fixedDeltaTime);
        spin.y = helm.Before(rate, spin.y * Mathf.Rad2Deg) * Mathf.Deg2Rad;
        body.angularVelocity = spin;
    }

    // The whole mass sits on the front bogie, where the game's one spring carries it. The game moves the centre of mass
    // whenever the mass of a part changes.
    private void Weigh()
    {
        float mass = body.mass;
        if (mass == weighed && body.centerOfMass == Vector3.zero) return;
        weighed = mass;
        body.automaticCenterOfMass = body.automaticInertiaTensor = false;
        body.centerOfMass = Vector3.zero;
        float x = Ballast.x * Ballast.x, y = Ballast.y * Ballast.y, z = Ballast.z * Ballast.z;
        body.inertiaTensor = new Vector3(y + z, x + z, x + y) * (mass / 12f);
        body.inertiaTensorRotation = Quaternion.identity;
    }

    // ---- wreck ----

    // At build: which piece of the wreck stands for which part of the train, and a box on every car in place of one round them
    // all. The game leaves the wreck on the unit's root, every piece at rest: PoseWreck then sets them as the train stood.
    private void SortWreck(GroundBuild build)
    {
        var found = new List<Transform>();
        var children = new List<int>();
        GameObject lies = GameRefs.GroundRefs.VehicleWreckageRef != null ? GameRefs.GroundRefs.VehicleWreckageRef(build.Vehicle) : null;
        if (lies != null)
        {
            for (int i = 0; i < lies.transform.childCount; i++)
            {
                Transform piece = lies.transform.GetChild(i), part = build.Node(piece.name);
                Mesh mesh = MeshOf(piece);
                if (mesh == null || MeshOf(part) != mesh) continue; // the donor's own
                found.Add(part);
                children.Add(i);
            }
            if (lies.TryGetComponent(out Rigidbody loose)) loose.isKinematic = true;
            if (lies.TryGetComponent(out BoxCollider round))
            {
                round.center = new Vector3(0f, 1f - railBelow, 0f);
                round.size = new Vector3(2.4f, 1.4f, 3f); // the front bogie
            }
            foreach (Transform box in build.Prefixed("col_car"))
            {
                Transform piece = lies.transform.Find(box.parent.name);
                Mesh mesh = MeshOf(box);
                if (piece == null || mesh == null) continue;
                BoxCollider solid = piece.gameObject.AddComponent<BoxCollider>();
                solid.center = box.localPosition + mesh.bounds.center;
                solid.size = mesh.bounds.size;
            }
        }
        parts = found.ToArray();
        pieces = children.ToArray();
    }

    private static Mesh MeshOf(Transform node)
    {
        MeshFilter filter = node != null ? node.GetComponent<MeshFilter>() : null;
        return filter != null ? filter.sharedMesh : null;
    }

    // Seconds after its death the game hides the train and leaves a copy of its wreck. Until then this one keeps a wreck of its
    // own up to date: the cars where they stand, turrets and doors as they were, on the track that lies under them.
    private void PoseWreck()
    {
        if (wreck == null)
        {
            var wreckRef = GameRefs.GroundRefs.VehicleWreckageRef;
            GameObject plain = wreckRef != null ? wreckRef(vehicle) : null;
            if (plain == null || remains != null) return;
            remains = new GameObject("AT86Remains");
            remains.SetActive(false); // nothing on it may wake up
            GameObject own = Instantiate(plain, remains.transform, false);
            own.name = plain.name;
            wreck = own.transform;
            wreckRef(vehicle) = own;
        }
        Quaternion level = Quaternion.Inverse(transform.rotation);
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null)
                wreck.GetChild(pieces[i]).SetLocalPositionAndRotation(transform.InverseTransformPoint(parts[i].position), level * parts[i].rotation);
        if (bed != null) bed.CopyTo(wreck, transform);
    }
}

// The track panels of one train. They lie in the world, not on the train.
internal sealed class GroundTrackBed
{
    private const float DeepM = 0.6f; // a panel that is not out yet lies this far under its place

    private readonly GameObject root;
    private readonly Transform[] panels = new Transform[TrainWay.Panels];
    private readonly MeshFilter[] shapes = new MeshFilter[TrainWay.Panels];
    private readonly long[] numbers = new long[TrainWay.Panels];
    private readonly float[] sunk = new float[TrainWay.Panels];
    private readonly bool[] settled = new bool[TrainWay.Panels];
    private Transform[] copies;
    private int laid = -1;

    internal bool Hidden => root != null && !root.activeSelf;

    internal GroundTrackBed(Material material, int layer)
    {
        root = new GameObject("AT86Track") { layer = layer };
        root.transform.SetParent(Datum.origin, false);
        for (int i = 0; i < panels.Length; i++)
        {
            Transform panel = Panel(root.transform, i, material);
            panels[i] = panel;
            shapes[i] = panel.GetComponent<MeshFilter>();
            numbers[i] = long.MinValue;
        }
    }

    private static Transform Panel(Transform parent, int number, Material material)
    {
        var panel = new GameObject("track_" + number, typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
        panel.SetActive(false);
        panel.transform.SetParent(parent, false);
        MeshRenderer renderer = panel.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return panel.transform;
    }

    internal void Lay(TrainWay way, Vector3 frame, Mesh[] bends)
    {
        if (root == null) return; // the scene it lay in is gone
        if (!root.activeSelf) root.SetActive(true);
        bool anew = laid != way.Laid;
        laid = way.Laid;
        long oldest = way.OldestPanel, newest = way.NewestPanel;
        for (int i = 0; i < panels.Length; i++)
            if (numbers[i] < oldest || numbers[i] > newest) Show(i, false);
        for (long number = oldest; number <= newest; number++)
        {
            int i = (int)((number % panels.Length + panels.Length) % panels.Length); // backing up, the count may fall below nought
            float deep = way.Sunk(number);
            bool stays = way.Settled(number);
            if (!anew && numbers[i] == number && settled[i] && stays && sunk[i] == deep) continue;
            numbers[i] = number;
            settled[i] = stays;
            sunk[i] = deep;
            Show(i, deep < 1f);
            if (deep >= 1f) continue;
            way.Panel(number, out Vec3 from, out Vec3 to, out int bent);
            Vector3 middle = frame + ((from + to) * 0.5f).ToUnity() + Vector3.down * (DeepM * deep);
            panels[i].SetPositionAndRotation(middle, Quaternion.LookRotation((to - from).ToUnity(), Vector3.up));
            shapes[i].sharedMesh = bends[bent + TrainWay.MostBent];
        }
    }

    private void Show(int i, bool on)
    {
        if (panels[i].gameObject.activeSelf != on) panels[i].gameObject.SetActive(on);
    }

    // The panels as they lie, as children of a wreck that will be left at `place`.
    internal void CopyTo(Transform wreck, Transform place)
    {
        if (root == null) return;
        if (copies == null)
        {
            copies = new Transform[panels.Length];
            Material material = panels[0].GetComponent<MeshRenderer>().sharedMaterial;
            for (int i = 0; i < copies.Length; i++) copies[i] = Panel(wreck, i, material);
        }
        Quaternion level = Quaternion.Inverse(place.rotation);
        for (int i = 0; i < copies.Length; i++)
        {
            bool on = root.activeSelf && panels[i].gameObject.activeSelf;
            copies[i].gameObject.SetActive(on);
            if (!on) continue;
            copies[i].SetLocalPositionAndRotation(place.InverseTransformPoint(panels[i].position), level * panels[i].rotation);
            copies[i].GetComponent<MeshFilter>().sharedMesh = shapes[i].sharedMesh;
        }
    }

    internal void Hide()
    {
        if (root != null) root.SetActive(false);
    }

    internal void Destroy()
    {
        if (root != null) Object.Destroy(root);
    }
}
