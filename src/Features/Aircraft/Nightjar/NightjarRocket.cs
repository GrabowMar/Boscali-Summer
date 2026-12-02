using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    // A native continuous-fire station. Unit's firing mask replays Fire on observing peers;
    // only the machine simulating the aircraft applies forces to its rigidbody.
    internal sealed class NightjarRocket : Weapon
    {
        internal const int Endurance = 65;
        internal float SecondsRemaining { get; private set; }
        internal bool Burning => throttle > 0f;
        private Aircraft aircraft;
        private NightjarPlumes plumes;
        private IRSource heat;
        private float heldUntil = -1f;
        private float throttle;

        public override void AttachToHardpoint(Aircraft craft, Hardpoint point, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(craft, point, weaponMount);
            aircraft = craft;
            plumes = GetComponent<NightjarPlumes>();
            RequestRearmLevel = 1f;
            SecondsRemaining = ammo = Endurance;
            point.ModifyMass(SecondsRemaining * info.massPerRound);
        }

        public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
        {
            if (aircraft == null || aircraft.disabled || SecondsRemaining <= 0f || station == null) return;
            station.LastFiredTime = Time.timeSinceLevelLoad;
            heldUntil = station.LastFiredTime + .12f;
        }

        public override int GetAmmoLoaded() => ammo;
        public override int GetAmmoTotal() => ammo;
        public override int GetFullAmmo() => Endurance;
        public override float GetMass() => SecondsRemaining * info.massPerRound;

        public override void Rearm(int ammoToRearm, WeaponStation station)
        {
            if (ammoToRearm <= 0 || !IsAttached()) return;
            SetCharge(ammoToRearm >= Endurance - ammo ? Endurance : SecondsRemaining + ammoToRearm);
            ReportReloading(false);
        }

        private void SetCharge(float value)
        {
            hardpoint.ModifyMass((value - SecondsRemaining) * info.massPerRound);
            SecondsRemaining = value;
            int seconds = Mathf.CeilToInt(value);
            if (seconds == ammo) return;
            ammo = seconds;
            if (weaponStation == null) return;
            weaponStation.Ammo = ammo;
            weaponStation.Updated();
        }

        private void FixedUpdate()
        {
            if (aircraft == null || weaponStation == null) return;
            // The game's ammo RPC reports whole seconds when firing stops. Preserve fractional charge
            // between short bursts unless the server actually reported a different count.
            if (!aircraft.IsServer && weaponStation.Ammo != ammo)
                SetCharge(Mathf.Clamp(weaponStation.Ammo, 0, Endurance));
            if (aircraft.disabled || SecondsRemaining <= 0f || !IsAttached() || hardpoint.GetMount() != mount)
            {
                if (Burning) SetThrottle(0f);
                return;
            }

            float dt = Time.fixedDeltaTime;
            bool held = aircraft.LocalSim ? Time.timeSinceLevelLoad <= heldUntil : aircraft.NetworkremoteWeaponStates.Get(weaponStation.Number);
            float power = Mathf.MoveTowards(throttle, held ? 1f : 0f, dt / (held ? .28f : .14f));
            float consumed = Mathf.Min(SecondsRemaining, power * dt);
            SetThrottle(consumed / dt);
            if (aircraft.LocalSim && aircraft.rb != null && Burning)
            {
                float speed = aircraft.rb.velocity.magnitude;
                float acceleration = 33f * (1f - Mathf.InverseLerp(1800f, 2300f, speed));
                aircraft.rb.AddForce(aircraft.transform.forward * (acceleration * throttle * aircraft.GetMass()));
            }

            // Attitude jets remain available while the pilot selects another station during the coast.
            float authority = Mathf.InverseLerp(14500f, 24000f, aircraft.GlobalPosition().y);
            if (authority > 0f)
            {
                var input = aircraft.GetInputs();
                var rates = new Vector3(input.pitch * .48f, input.yaw * .35f, -input.roll * .9f);
                float reserve = Mathf.Max(0f, SecondsRemaining - consumed);
                if (aircraft.LocalSim && aircraft.rb != null && reserve > 0f)
                {
                    var angular = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity);
                    Vector3 correction = Vector3.ClampMagnitude((rates - angular) * 2f, 1.1f);
                    aircraft.rb.AddTorque(aircraft.transform.TransformDirection(correction * authority), ForceMode.Acceleration);
                }
                consumed += Mathf.Min(reserve, dt * .04f * authority * Mathf.Clamp01(rates.magnitude));
            }
            if (consumed > 0f) SetCharge(Mathf.Max(0f, SecondsRemaining - consumed));
        }

        private void SetThrottle(float value)
        {
            throttle = value;
            if (plumes != null) plumes.SetPower(throttle);
            if (Burning)
            {
                if (heat == null)
                {
                    heat = new IRSource(transform, 0f, false);
                    aircraft.AddIRSource(heat);
                }
                heat.intensity = throttle * 5f;
            }
            else if (heat != null)
            {
                aircraft.RemoveIRSource(heat);
                heat = null;
            }
        }

        private void OnDestroy()
        {
            if (heat != null && aircraft != null) aircraft.RemoveIRSource(heat);
            if (hardpoint != null && SecondsRemaining > 0f) hardpoint.ModifyMass(-SecondsRemaining * info.massPerRound);
        }
    }
}
