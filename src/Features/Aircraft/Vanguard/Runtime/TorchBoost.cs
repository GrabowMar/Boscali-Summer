using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class TorchBoost
    {
        public static readonly Type[] PatchTypes = Type.EmptyTypes;
        private const string Name = "SRB-2 Torch";
        private const float AxisBelowSaddle = 0.273f;
        private const float NozzleX = 0.182f;

        public static void Register(ModuleContext context)
        {
            RuntimeStores.Add(new StoreRecipe
            {
                Key = VanguardKeys.TorchMount,
                Donor = "AGM_heavy_single",
                Carriers = new[] { "AGM_heavy_single", "AGM_heavy_triple", "ARM1_single" },
                Ready = () => GameAccess.VlsBoosterOrNull() != null,
                Build = Build
            });
            context.AddSceneService<TorchHud>(60);
        }

        private static void Build(WeaponMount mount)
        {
            GameObject root = mount.prefab;
            Vector3 at = Vector3.zero;
            Quaternion turn = Quaternion.identity;
            Weapon[] rails = root.GetComponentsInChildren<Weapon>(true);
            if (rails.Length > 0)
            {
                at = root.transform.InverseTransformPoint(rails[0].transform.position);
                turn = Quaternion.Inverse(root.transform.rotation) * rails[0].transform.rotation;
            }
            foreach (Weapon rail in rails)
                if (rail != null) UnityEngine.Object.DestroyImmediate(rail.transform == root.transform ? (UnityEngine.Object)rail : rail.gameObject);

            VLSBooster source = GameAccess.VlsBoosterOrNull();
            GameObject bottle = UnityEngine.Object.Instantiate(source.gameObject, root.transform);
            bottle.name = "TorchBottle";
            foreach (MonoBehaviour part in bottle.GetComponentsInChildren<MonoBehaviour>(true))
                if (part != null && !(part is TrailEmitter)) UnityEngine.Object.DestroyImmediate(part);
            foreach (Collider collider in bottle.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);

            MeshFilter shape = bottle.GetComponent<MeshFilter>();
            Vector3 size = Vector3.Scale(shape != null && shape.sharedMesh != null ? shape.sharedMesh.bounds.size : Vector3.forward, source.transform.lossyScale);
            int axis = size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);
            Vector3 along = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
            bottle.transform.localPosition = at;
            bottle.transform.localRotation = turn * Quaternion.FromToRotation(along, Vector3.forward);
            bottle.transform.localScale = source.transform.localScale * (TorchProfile.BottleLength / Mathf.Max(.01f, size[axis]));
            if (StoreArt.Prefab(StoreArt.Torch) != null)
            {
                GameObject plume = bottle;
                plume.name = "TorchPlume";
                bottle = new GameObject("TorchBottle");
                bottle.transform.SetParent(root.transform, false);
                bottle.transform.localPosition = at;
                bottle.transform.localRotation = turn;
                GameObject model = StoreArt.Spawn(StoreArt.Torch, bottle.transform);
                model.transform.localPosition = Vector3.up * AxisBelowSaddle;
                StoreArt.Bounds(bottle.transform, model.transform, out Bounds body);
                StoreArt.Bounds(bottle.transform, plume.transform, out Bounds casing);
                plume.transform.SetParent(bottle.transform, true);
                plume.transform.localPosition += Vector3.forward * (body.min.z - casing.min.z);
                if (plume.TryGetComponent(out MeshRenderer drum)) UnityEngine.Object.DestroyImmediate(drum);
                if (plume.TryGetComponent(out MeshFilter drumShape)) UnityEngine.Object.DestroyImmediate(drumShape);

                GameObject twin = UnityEngine.Object.Instantiate(plume, bottle.transform);
                twin.name = "TorchPlume";
                foreach (AudioSource roar in twin.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(roar);
                twin.transform.localPosition = plume.transform.localPosition + Vector3.right * NozzleX;
                plume.transform.localPosition -= Vector3.right * NozzleX;
            }
            TorchFx.Quiet(bottle);
            bottle.AddComponent<TorchFx>();

            WeaponInfo info = UnityEngine.Object.Instantiate(mount.info);
            info.name = "WI_VG_Torch";
            info.weaponPrefab = null;
            info.weaponName = Name;
            info.shortName = "SRB-2";
            info.description = "Strap-on boost rockets, burned like a throttle: hold fire and every TORCH bottle pushes along the nose at nearly two g, let go and they wait. Thirty seconds of full thrust per load; bottles on one wing only yaw the jet away from that side; dry casings drop away, and the burn shows up hot to heat seekers.";
            info.effectiveness = default;
            info.targetRequirements = new TargetRequirements { maxRange = 1000f };
            info.pK = 0f;
            info.fireInterval = 0f;
            info.muzzleVelocity = 0f;
            info.maxSpeed = 0f;
            info.pierceDamage = 0f;
            info.blastDamage = 0f;
            info.visibilityWhenFired = 0f;
            info.costPerRound = TorchProfile.Cost;
            info.massPerRound = TorchProfile.FuelKg;
            info.missile = info.bomb = info.glideBomb = info.boresight = info.laserGuided = info.overHorizon = info.nuclear = info.strategic = false;
            info.useWeaponDoors = false;

            TorchPod pod = bottle.AddComponent<TorchPod>();
            pod.info = info;
            pod.Rearmable = true;

            mount.info = info;
            mount.mountName = Name;
            mount.ammo = 1;
            mount.emptyMass = TorchProfile.EmptyKg;
            mount.mass = TorchProfile.EmptyKg + TorchProfile.FuelKg;
        }
    }

    internal sealed class TorchPod : Weapon
    {
        private static readonly Dictionary<Aircraft, List<TorchPod>> Fleet = new Dictionary<Aircraft, List<TorchPod>>();
        private static readonly Dictionary<Aircraft, float> HeldUntil = new Dictionary<Aircraft, float>();
        private static readonly Dictionary<Aircraft, float> NextReplay = new Dictionary<Aircraft, float>();
        private static readonly FieldInfo NextRound = AccessTools.Field(typeof(WeaponStation), "weaponIndex");
        private Aircraft craft;
        private TorchFx fx;
        private bool burning, spent;
        private float throttle, fuel;

        public static bool Burn(Aircraft aircraft, out int lit, out float left, out float thrust)
        {
            lit = 0;
            left = thrust = 0f;
            if (aircraft == null || !Fleet.TryGetValue(aircraft, out List<TorchPod> pods)) return false;
            foreach (TorchPod pod in pods)
            {
                left = Mathf.Max(left, TorchProfile.SecondsLeft(pod.fuel));
                if (!pod.burning) continue;
                lit++;
                thrust = Mathf.Max(thrust, pod.throttle);
            }
            return lit > 0;
        }

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint point, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(aircraft, point, weaponMount);
            craft = aircraft;
            fx = GetComponent<TorchFx>();
            ammo = 1;
            fuel = info.massPerRound;
            point.ModifyMass(fuel);
            if (!Fleet.TryGetValue(aircraft, out List<TorchPod> pods)) Fleet[aircraft] = pods = new List<TorchPod>();
            pods.Add(this);
        }

        public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
        {
            if (craft == null) return;
            float now = Time.timeSinceLevelLoad;

            bool replay = !aimpoint.Equals(default(GlobalPosition));
            if (replay)
            {
                if (craft.LocalSim) return;
                HeldUntil[craft] = now + TorchProfile.ReplayHold;
                if (station == null) return;
                NextRound?.SetValue(station, -1);
                station.Ammo += 1;
                return;
            }
            HeldUntil[craft] = now + TorchProfile.HoldGrace;
            if (station == null || !craft.LocalSim || !Lit(craft)) return;
            if (NextReplay.TryGetValue(craft, out float due) && now < due) return;
            NextReplay[craft] = now + TorchProfile.ReplayInterval;
            GlobalPosition ahead = craft.GlobalPosition() + craft.transform.forward * 50000f;
            if (craft.IsServer) craft.RpcLaunchMissile(station.Number, target, ahead);
            else if (craft.HasAuthority) craft.CmdLaunchMissile(station.Number, target, ahead);
        }

        public override void Rearm(int ammoToRearm, WeaponStation station)
        {
            if (burning) Quench();
            if (fuel >= info.massPerRound && !spent) return;
            hardpoint.ModifyMass(info.massPerRound - fuel);
            fuel = info.massPerRound;
            spent = false;
            throttle = 0f;
            ammo = 1;
            if (fx != null) fx.Restore();
            if (station != null) NextRound?.SetValue(station, 0);
            ReportReloading(false);
        }

        public override int GetAmmoLoaded() => ammo;

        public override int GetAmmoTotal() => ammo;

        public override int GetFullAmmo() => 1;

        private static bool Lit(Aircraft aircraft)
        {
            if (!Fleet.TryGetValue(aircraft, out List<TorchPod> pods)) return false;
            foreach (TorchPod pod in pods) if (pod.burning) return true;
            return false;
        }

        private void FixedUpdate()
        {
            if (craft == null || spent) return;
            float dt = Time.fixedDeltaTime;
            bool held = fuel > 0f && IsAttached() && HeldUntil.TryGetValue(craft, out float until) && Time.timeSinceLevelLoad < until;
            throttle = TorchProfile.Throttle(throttle, held, dt);
            if (throttle > 0f && !burning)
            {
                burning = true;
                if (fx != null) fx.Ignite(craft);
            }
            if (!burning) return;
            float used = TorchProfile.Burn(fuel, throttle, dt);
            fuel -= used;
            hardpoint.ModifyMass(-used);
            if (craft.LocalSim && craft.rb != null && IsAttached())
            {
                int lit = 0;
                foreach (TorchPod pod in Fleet[craft]) if (pod.burning) lit++;

                Vector3 com = craft.rb.worldCenterOfMass;
                float side = Vector3.Dot(transform.position - com, craft.transform.right) * TorchProfile.Steer;
                craft.rb.AddForceAtPosition(craft.transform.forward * TorchProfile.Force(craft.GetMass(), lit, throttle), com + craft.transform.right * side);
            }
            if (fuel <= 0f || !IsAttached()) Burnout();
            else if (throttle <= 0f) Quench();
        }

        private void Update()
        {
            if (burning && fx != null) fx.Tick(throttle);
        }

        private void Quench()
        {
            burning = false;
            throttle = 0f;
            if (fx != null) fx.Out();
        }

        private void Burnout()
        {
            Quench();
            spent = true;
            ammo = 0;
            if (fuel > 0f) hardpoint.ModifyMass(-fuel);
            fuel = 0f;
            if (fx != null) fx.Separate();
            if (weaponStation != null) weaponStation.Ammo = Mathf.Max(0, weaponStation.Ammo - 1);
        }

        private void OnDestroy()
        {
            if (hardpoint != null && fuel > 0f) hardpoint.ModifyMass(-fuel);
            if (ReferenceEquals(craft, null) || !Fleet.TryGetValue(craft, out List<TorchPod> pods)) return;
            pods.Remove(this);
            if (pods.Count > 0) return;

            Fleet.Remove(craft);
            HeldUntil.Remove(craft);
            NextReplay.Remove(craft);
        }
    }
}
