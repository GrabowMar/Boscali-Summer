using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    // Drone guns fire through the game's own Gun.SpawnBullet: the prefab's tracers, spread, fuse, muzzle flash,
    // sound, casings, recoil and impact effects. The drone owns cadence and aim; the gun stays disabled
    // (its FixedUpdate needs a WeaponStation a drone does not have).
    internal static class DroneGuns
    {
        public static void Shoot(Gun gun, Transform aim, Unit shooter, Unit target)
        {
            if (gun.attachedUnit == null) gun.AttachToUnit(shooter);
            if (gun.bulletSim == null) gun.bulletSim = BulletSim.Create(shooter, gun, null);
            // SpawnBullet sends a per-shot RPC through weaponStation for slow guns; we have none, so stay below its 0.2 s cut-off.
            if (gun.fireInterval > .2f) gun.fireInterval = .2f;
            Vector3 position = aim.position;
            Quaternion rotation = aim.rotation;
            if (gun.muzzles != null) foreach (Transform muzzle in gun.muzzles)
                if (muzzle != null) muzzle.SetPositionAndRotation(position, rotation);
            if (gun.muzzleParticles != null) foreach (ParticleSystem flash in gun.muzzleParticles)
                if (flash != null)
                {
                    flash.transform.SetPositionAndRotation(position, rotation);
                    if (flash.TryGetComponent<ParticleSystemRenderer>(out var renderer)) renderer.enabled = true;
                }
            gun.SetTarget(target);
            if (HasSound(gun) && gun.muzzles != null && gun.muzzles.Length > 0) gun.SpawnBullet(0f);
            else Fallback(gun, aim, shooter, target);
            gun.lastFired = Time.timeSinceLevelLoad;
        }

        // Lets a sustained-fire loop sound stop; the disabled gun's FixedUpdate would normally do this.
        public static void Tick(Gun gun)
        {
            if (gun != null && gun.sources != null && gun.sources.Length > 1) gun.LoopSounds();
        }

        // ShotSound indexes sources/fireSounds without checks; a gun whose rig lacks them would throw before the bullet spawns.
        private static bool HasSound(Gun gun) => gun.sources != null &&
            (gun.sources.Length > 1 || (gun.sources.Length == 1 && gun.fireSounds != null && gun.fireSounds.Length > 0));

        // Same bullet, tracer and flash as SpawnBullet, minus the sound.
        private static void Fallback(Gun gun, Transform aim, Unit shooter, Unit target)
        {
            if (gun.muzzleParticles != null) foreach (ParticleSystem flash in gun.muzzleParticles) if (flash != null) flash.Play();
            Vector3 inherit = shooter.rb != null ? shooter.rb.velocity : Vector3.zero;
            gun.bulletSim.AddBullet(aim, inherit + aim.forward * gun.info.muzzleVelocity, gun.bulletSpread, gun.bulletSelfDestruct,
                true, gun.tracerSize, gun.tracerColor, 0f, target);
        }
    }
}
