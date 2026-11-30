using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal struct SkywellView
    {
        public uint Tanker;
        public TenderState State;
        public uint Receiver;
        public ushort FuelKg;
        public byte Rounds;

        public PitOrder Order;
        public PitJobKind Job;
        public byte JobStation;
        public byte JobIndex;
        public byte JobCount;
        public byte JobTenths;
        public byte StateTenths;
        public ushort Flags;
        public ushort PitTenths;

        public uint Released;
        public byte ReleaseKind;
        public byte Cooldown;
        public float At;

        public bool Active => State != TenderState.Stowed;

        public float StateAge => StateTenths / 10f + Mathf.Max(0f, Time.timeSinceLevelLoad - At);

        public float CooldownLeft(uint id) =>
            Released != 0u && Released == id ? Mathf.Max(0f, Cooldown - (Time.timeSinceLevelLoad - At)) : 0f;
    }

    internal static class SkywellBoard
    {
        public static readonly Dictionary<uint, SkywellView> Views = new Dictionary<uint, SkywellView>();
        public static System.Action<SkywellView> Changed;

        public static float HotLockUntil;

        public static Aircraft Resolve(uint id) =>
            id != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) ? u as Aircraft : null;

        public static void Set(SkywellView view)
        {
            view.At = Time.timeSinceLevelLoad;
            Views[view.Tanker] = view;
            Changed?.Invoke(view);
        }

        public static WeaponStation KitStation(Aircraft a)
        {
            if (a == null || a.weaponStations == null) return null;
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                WeaponStation s = a.weaponStations[i];
                if (!IsKit(s?.WeaponInfo)) continue;
                if (s.Weapons != null && s.Weapons.Count > 0 && s.Weapons[0] != null)
                {
                    Weapon weapon = s.Weapons[0];
                    Transform exterior = ExteriorAnchor(weapon.transform);
                    if (exterior != null && (!exterior.IsChildOf(a.transform) || !weapon.IsAttached())) continue;
                }
                return s;
            }
            return null;
        }

        private static readonly Dictionary<WeaponInfo, bool> KitInfos = new Dictionary<WeaponInfo, bool>();

        public static bool IsKit(WeaponInfo info)
        {
            if (info == null) return false;
            if (!KitInfos.TryGetValue(info, out bool kit)) KitInfos[info] = kit = info.name.Contains(VanguardKeys.SkywellInfo);
            return kit;
        }

        public static Transform Mount(Aircraft tanker)
        {
            WeaponStation s = KitStation(tanker);
            return s != null && s.Weapons.Count > 0 && s.Weapons[0] != null ? s.Weapons[0].transform : tanker.transform;
        }

        internal static Transform ExteriorAnchor(Transform mount)
        {
            SkywellDeckAnchor deck = mount.GetComponentInParent<SkywellDeckAnchor>(true);
            return deck != null ? deck.transform : null;
        }

        public static Vector3 Anchor(Aircraft tanker) => ServiceAnchor(tanker, out _).position;

        // A carrier with its own exterior dock cruises faster than a kit-carrying transport (the Groza tops out at 170 m/s).
        public static float SpeedMargin(Aircraft tanker)
        {
            ServiceAnchor(tanker, out bool external);
            return external ? SkywellZone.ExteriorSpeedMargin : 0f;
        }

        private static Transform ServiceAnchor(Aircraft tanker, out bool external)
        {
            Transform mount = Mount(tanker);
            Transform exterior = ExteriorAnchor(mount);
            external = exterior != null;
            return external ? exterior : mount;
        }

        public static void Rel(Aircraft tanker, Aircraft receiver, out Vector3 rel, out float relSpeed, out float relForward, out float roll)
        {
            Transform tt = tanker.transform, rt = receiver.transform;
            Transform deck = ServiceAnchor(tanker, out bool exterior);
            rel = tt.InverseTransformDirection(rt.position - deck.position);
            Vector3 dv = ReferenceVelocity(receiver, exterior) - ReferenceVelocity(tanker, exterior);
            relSpeed = dv.magnitude;
            relForward = Vector3.Dot(dv, tt.forward);
            roll = SkywellZone.Roll(tt.right, tt.up, tt.forward, rt.forward, rt.up);
        }

        internal static Vector3 TankerVelocity(Aircraft tanker)
        {
            if (!tanker.remoteSim) return Velocity(tanker);
            ServiceAnchor(tanker, out bool exterior);
            return ReferenceVelocity(tanker, exterior);
        }

        private static Vector3 ReferenceVelocity(Aircraft aircraft, bool exterior) =>
            exterior && aircraft.rb != null ? aircraft.rb.velocity : Velocity(aircraft);

        private struct Track
        {
            public GlobalPosition Pos;
            public float Time;
            public Vector3 Vel;
        }

        private static readonly Dictionary<Aircraft, Track> tracks = new Dictionary<Aircraft, Track>();
        private const float VelocityBaseline = 0.4f;

        public static Vector3 Velocity(Aircraft a)
        {
            if (a.rb != null && !a.remoteSim) return a.rb.velocity;
            float now = UnityEngine.Time.timeSinceLevelLoad;
            GlobalPosition p = a.GlobalPosition();
            if (tracks.TryGetValue(a, out Track t))
            {
                float dt = now - t.Time;
                if (dt < VelocityBaseline && dt >= 0f) return t.Vel;
                if (dt < 2f && dt > 0f) t.Vel = Vector3.Lerp(t.Vel, (p - t.Pos) / dt, 0.7f);
                else t.Vel = a.rb != null ? a.rb.velocity : Vector3.zero;
            }
            else
            {
                if (tracks.Count > 64) tracks.Clear();
                t.Vel = a.rb != null ? a.rb.velocity : Vector3.zero;
            }
            t.Pos = p;
            t.Time = now;
            tracks[a] = t;
            return t.Vel;
        }

        public static Vector3 FuelPoint(Aircraft receiver)
        {
            Bounds b = LocalBounds(receiver);
            return receiver.transform.TransformPoint(new Vector3(b.center.x, b.min.y + 0.25f, b.center.z + b.extents.z * 0.2f));
        }

        public static Vector3 PylonPoint(Aircraft receiver)
        {
            Bounds b = LocalBounds(receiver);
            return receiver.transform.TransformPoint(new Vector3(-b.extents.x * 0.3f, b.min.y + 0.3f, b.center.z + 0.5f));
        }

        private struct CachedBounds
        {
            public Bounds Bounds;
            public float Until;
        }

        private static readonly Dictionary<Aircraft, CachedBounds> boundsCache = new Dictionary<Aircraft, CachedBounds>();

        private static readonly Bounds GenericAirframe = new Bounds(Vector3.zero, new Vector3(11f, 3.5f, 16f));

        private static bool GearHangs(Aircraft a) =>
            a.gearState == LandingGear.GearState.LockedExtended || a.gearState == LandingGear.GearState.Extending || a.gearState == LandingGear.GearState.Retracting;

        public static Bounds LocalBounds(Aircraft a)
        {
            float now = UnityEngine.Time.unscaledTime;
            if (boundsCache.TryGetValue(a, out CachedBounds cached) && now < cached.Until) return cached.Bounds;
            if (boundsCache.Count > 64) boundsCache.Clear();
            Transform root = a.transform;
            bool any = false;
            var b = new Bounds();

            foreach (Renderer rd in a.GetComponentsInChildren<Renderer>())
            {
                if (!(rd is MeshRenderer) && !(rd is SkinnedMeshRenderer)) continue;
                if (rd.GetComponentInParent<Weapon>() != null) continue;
                Add(root, rd.transform, rd.localBounds, 80f, ref b, ref any);
            }
            if (!any || b.size.magnitude < 8f)
            {
                any = false;
                foreach (Collider c in a.GetComponentsInChildren<Collider>())
                    if (c is BoxCollider box) Add(root, c.transform, new Bounds(box.center, box.size), 80f, ref b, ref any);
                    else if (c is MeshCollider mc && mc.sharedMesh != null && !c.isTrigger) Add(root, c.transform, mc.sharedMesh.bounds, 80f, ref b, ref any);
            }
            if (!any || b.size.magnitude < 8f) b = GenericAirframe;
            boundsCache[a] = new CachedBounds { Bounds = b, Until = GearHangs(a) ? now + 0.5f : float.PositiveInfinity };
            return b;
        }

        private static void Add(Transform root, Transform from, Bounds local, float maxSize, ref Bounds into, ref bool any)
        {
            if (Vector3.Scale(local.size, from.lossyScale).magnitude > maxSize) return;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = root.InverseTransformPoint(from.TransformPoint(corner));
                if (p.magnitude > 60f) continue;
                if (!any) into = new Bounds(p, Vector3.zero);
                else into.Encapsulate(p);
                any = true;
            }
        }
    }

    internal readonly struct SkywellSlot
    {
        public readonly Aircraft Tanker;
        public readonly Vector3 Offset;

        public SkywellSlot(Aircraft tanker, Vector3 offset)
        {
            Tanker = tanker;
            Offset = offset;
        }

        public Vector3 World => SkywellBoard.Anchor(Tanker) + Tanker.transform.TransformDirection(Offset);
    }
}
