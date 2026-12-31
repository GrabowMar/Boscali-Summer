using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The Ifrit's hit volumes sit 4-5 m off the Nightjar's art. At every physics-mode switch each part's donor MeshCollider takes a
// convex hull of that part's own art. The template keeps the donor shapes, so UnitPart.Awake still measures the donor
// collisionSize. Each switch puts the donor shapes back first and freezes the centre of mass and inertia they give, stores
// included, so the flight model stays the Ifrit's. Shot-off pieces take their art hull's own, so they tumble about the art.
internal sealed class NightjarHitShapes : MonoBehaviour
{
    private const float NoArtCube = .5f;

    [SerializeField] private MeshCollider[] colliders;
    [SerializeField] private Mesh[] donor;
    [SerializeField] private Mesh[] art;
    private readonly HashSet<Rigidbody> frozen = new HashSet<Rigidbody>();

    // Template time, after every art piece and collider exists.
    internal static void Install(Aircraft aircraft)
    {
        Transform root = aircraft.transform;
        var points = new Dictionary<AeroPart, List<Vector3>>();
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            string name = filter.name;
            Mesh mesh = filter.sharedMesh;
            // The slot plume is GPU-only exhaust. It must never contribute to a physical hull.
            if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0 || name == "Nightjar slot plume") continue;
            // Gear legs and their doors swing below the hull; the booster is a separate store.
            if (!name.StartsWith("Nightjar ", StringComparison.Ordinal) ||
                name.StartsWith("Nightjar damage ", StringComparison.Ordinal) || name.Contains("NightjarGear_") ||
                name.Contains("NightjarHinge_Gear") || name.Contains("NightjarBooster")) continue;
            AeroPart owner = filter.GetComponentInParent<AeroPart>(true);
            if (owner == null) continue;
            if (!points.TryGetValue(owner, out List<Vector3> list)) points[owner] = list = new List<Vector3>();
            Matrix4x4 toPart = owner.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (Vector3 vertex in mesh.vertices) list.Add(toPart.MultiplyPoint3x4(vertex));
        }

        var centres = new Dictionary<AeroPart, Vector3>(); // root space
        foreach (KeyValuePair<AeroPart, List<Vector3>> pair in points)
            centres[pair.Key] = root.InverseTransformPoint(pair.Key.transform.TransformPoint(Centre(pair.Value)));

        var colliders = new List<MeshCollider>();
        var donor = new List<Mesh>();
        var art = new List<Mesh>();
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (!part.TryGetComponent(out MeshCollider collider) || !collider.enabled || collider.isTrigger || collider.sharedMesh == null) continue;
            Mesh shape;
            if (points.TryGetValue(part, out List<Vector3> own) && own.Count >= 4) shape = Hull(own, part.name);
            else
            {
                // Six Ifrit parts have no Nightjar art. Keep them hittable through a small volume inside the art they stand in
                // for: a child part's (tail_L carries the fin) or else the nearest.
                Vector3 from = root.InverseTransformPoint(part.transform.TransformPoint(collider.sharedMesh.bounds.center));
                if (!Nearest(part, from, centres, true, out Vector3 target) && !Nearest(part, from, centres, false, out target)) continue;
                shape = Cube(part.transform.InverseTransformPoint(root.TransformPoint(target)), part.name);
            }
            colliders.Add(collider);
            donor.Add(collider.sharedMesh);
            art.Add(shape);
        }

        NightjarHitShapes shapes = aircraft.gameObject.AddComponent<NightjarHitShapes>();
        shapes.colliders = colliders.ToArray();
        shapes.donor = donor.ToArray();
        shapes.art = art.ToArray();

        // Tank leaks, fires and fireballs spawn at the tank's pivot, in open air ahead of the Nightjar's wing.
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
        {
            AeroPart owner = tank.part as AeroPart;
            if (owner == null || !centres.TryGetValue(owner, out Vector3 centre)) continue;
            Vector3 local = tank.transform.InverseTransformPoint(root.TransformPoint(centre));
            if (local.sqrMagnitude > .25f) tank.gameObject.AddComponent<NightjarFireAnchor>().Local = local;
        }

        // Detach puffs spawn at the donor pivot: UnitPart.SpawnFragments instantiates them under the part with their own local
        // pose. Such parts get copies posed on the art, kept under the inactive template holder.
        Transform holder = root.parent;
        if (holder != null)
            foreach (KeyValuePair<AeroPart, Vector3> pair in centres)
            {
                GameObject[] effects = pair.Key.disintegrationEffects;
                Vector3 local = pair.Key.transform.InverseTransformPoint(root.TransformPoint(pair.Value));
                if (effects == null || local.sqrMagnitude < .25f) continue;
                for (int i = 0; i < effects.Length; i++)
                {
                    if (effects[i] == null) continue;
                    GameObject copy = Instantiate(effects[i], holder);
                    copy.transform.localPosition = local;
                    effects[i] = copy;
                }
            }

        // Neighbouring hulls overlap where the donor volumes did not.
        aircraft.gameObject.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
    }

    internal void UseDonor()
    {
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i] != null) colliders[i].sharedMesh = donor[i];
    }

    // Also run after every detach, so a simple-physics root drops the lost part's share as stock's automatic tensor does.
    internal void FreezeAndUseArt(Aircraft aircraft)
    {
        frozen.Clear();
        frozen.Add(aircraft.rb);
        var debris = new HashSet<Rigidbody>();
        foreach (UnitPart part in aircraft.partLookup)
            if (part != null && part.rb != null) (part.IsDetached() ? debris : frozen).Add(part.rb);
        debris.ExceptWith(frozen); // a merged child of a simple-physics piece still names the aircraft's body
        foreach (Rigidbody body in frozen)
        {
            if (body == null) continue;
            body.ResetCenterOfMass();
            body.ResetInertiaTensor();
            Vector3 centre = body.centerOfMass, inertia = body.inertiaTensor;
            Quaternion rotation = body.inertiaTensorRotation;
            body.centerOfMass = centre;
            body.inertiaTensor = inertia;
            body.inertiaTensorRotation = rotation;
        }
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i] != null) colliders[i].sharedMesh = art[i];
        foreach (Rigidbody body in debris)
        {
            if (body == null) continue;
            body.ResetCenterOfMass();
            body.ResetInertiaTensor();
        }
        if (TryGetComponent(out SkylarkCollisionFilter filter)) filter.IgnoreInternalContacts();
    }

    // Unity rescales an automatic inertia tensor when the mass changes, but not a set one; see NightjarMassPatch.
    internal bool IsFrozen(Rigidbody body) => body != null && frozen.Contains(body);

    internal void Release()
    {
        if (art == null) return;
        foreach (Mesh mesh in art)
            if (mesh != null) Destroy(mesh);
        art = null;
    }

    private static Vector3 Centre(List<Vector3> points)
    {
        var bounds = new Bounds(points[0], Vector3.zero);
        foreach (Vector3 point in points) bounds.Encapsulate(point);
        return bounds.center;
    }

    private static bool Nearest(AeroPart part, Vector3 from, Dictionary<AeroPart, Vector3> centres, bool childrenOnly, out Vector3 target)
    {
        target = default;
        float best = float.MaxValue;
        foreach (KeyValuePair<AeroPart, Vector3> pair in centres)
        {
            if (pair.Key == part) continue;
            Transform up = pair.Key.transform.parent;
            if (childrenOnly && (up == null || up.GetComponentInParent<AeroPart>(true) != part)) continue;
            float distance = (pair.Value - from).sqrMagnitude;
            if (distance < best) { best = distance; target = pair.Value; }
        }
        return best < float.MaxValue;
    }

    // Convex cooking reads only the vertices: drop duplicates and fan the rest into valid triangles.
    private static Mesh Hull(List<Vector3> points, string part)
    {
        var seen = new HashSet<Vector3Int>();
        var unique = new List<Vector3>();
        foreach (Vector3 point in points)
            if (seen.Add(Vector3Int.RoundToInt(point * 50f))) unique.Add(point);
        var triangles = new int[(unique.Count - 2) * 3];
        for (int i = 0; i < unique.Count - 2; i++)
        {
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = i + 2;
        }
        var mesh = new Mesh { name = "Nightjar hit hull " + part };
        if (unique.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(unique);
        mesh.SetTriangles(triangles, 0);
        Physics.BakeMesh(mesh.GetEntityId(), true, MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase);
        return mesh;
    }

    private static Mesh Cube(Vector3 centre, string part)
    {
        var corners = new List<Vector3>(8);
        for (int i = 0; i < 8; i++)
            corners.Add(centre + NoArtCube * .5f * new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        return Hull(corners, part);
    }
}

// Moves a Nightjar tank's leak, fire and fireball onto the wing art; see the FuelTank patches.
internal sealed class NightjarFireAnchor : MonoBehaviour
{
    [SerializeField] internal Vector3 Local;

    internal void Move(FuelTank tank)
    {
        if (tank.fireEffectSpawn != null) tank.fireEffectSpawn.transform.localPosition = Local;
        if (tank.fireballSpawn != null) tank.fireballSpawn.transform.localPosition = Local;
        if (tank.leakSystem != null) tank.leakSystem.transform.localPosition = Local;
    }

    // Stock FuelTank.FuelTankFire, centred on the art so the burning part's own hull stays inside the fire sphere.
    internal async UniTask Burn(FuelTank tank)
    {
        CancellationToken cancel = tank.destroyCancellationToken;
        while (!cancel.IsCancellationRequested)
        {
            float radius = tank.part.GetAverageRadius() * 1.5f;
            int count = Physics.OverlapSphereNonAlloc(tank.transform.TransformPoint(Local), radius, FuelTank.fireColliders);
            if (WaterManager.IsUnderWater(tank.transform.position) && tank.fireParticles != null) tank.fireParticles.ParentObjectCulled();
            for (int i = 0; i < count; i++)
                if (FuelTank.fireColliders[i].TryGetComponent(out IDamageable damageable))
                    damageable.TakeDamage(0f, 0f, 1f, tank.fireIntensity, 0f, PersistentID.None);
            await UniTask.Delay(1000);
        }
    }
}
