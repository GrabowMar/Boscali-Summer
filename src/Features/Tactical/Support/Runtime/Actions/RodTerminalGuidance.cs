using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class RodTerminalGuidance
    {
        private const float TerminalAltitude = 8000f;
        private const float SearchInterval = .2f;
        private const float LaserRadiusSquared = SpaceFireControl.MarkSnapRadius * SpaceFireControl.MarkSnapRadius;

        private readonly Missile missile;
        private readonly FactionHQ owner;
        private readonly GlobalPosition aim, unguidedImpact;
        private Unit laserTarget;
        private float nextSearch;

        public RodTerminalGuidance(Missile missile, FactionHQ owner, GlobalPosition aim, GlobalPosition unguidedImpact)
        {
            this.missile = missile;
            this.owner = owner;
            this.aim = aim;
            this.unguidedImpact = unguidedImpact;
        }

        public void Update(float now)
        {
            Rigidbody body = missile.rb;
            Vector3 center = aim.ToLocalPosition();
            if (owner == null || body == null || body.position.y - center.y > TerminalAltitude) return;

            if (now >= nextSearch)
            {
                nextSearch = now + SearchInterval;
                laserTarget = FindLaser(center);
            }

            GlobalPosition impact = IsLaserTarget(laserTarget) && DistanceSquared(center, laserTarget.transform.position) <= LaserRadiusSquared
                ? laserTarget.transform.GlobalPosition() : unguidedImpact;
            Vector3 direction = impact.ToLocalPosition() - body.position - Vector3.up * 5f;
            float speed = body.velocity.magnitude;
            if (direction.y >= 0f || speed <= 1f) return;

            // Artillery's native shell has no laser seeker. Keep its physics and collision while steering the descent.
            missile.SetAimpoint(impact, Vector3.zero);
            direction.Normalize();
            body.velocity = direction * speed;
            Quaternion rotation = body.rotation;
            body.MoveRotation(Quaternion.FromToRotation(rotation * Vector3.forward, direction) * rotation);
        }

        private Unit FindLaser(Vector3 center)
        {
            var units = UnitRegistry.allUnits;
            if (units == null) return null;

            Unit nearest = null;
            float best = LaserRadiusSquared;
            foreach (Unit candidate in units)
            {
                if (!IsLaserTarget(candidate)) continue;
                Vector3 position = candidate.transform.position;
                float distance = DistanceSquared(center, position);
                if (distance > best || RodGuard.FriendlyNear(owner, position.ToGlobalPosition())) continue;
                nearest = candidate;
                best = distance;
            }
            return nearest;
        }

        private bool IsLaserTarget(Unit unit) => unit != null && !unit.disabled && !(unit is Aircraft) && !(unit is Missile)
            && unit.NetworkHQ != null && unit.NetworkHQ != owner && owner.IsTargetLased(unit);

        private static float DistanceSquared(Vector3 center, Vector3 point)
        {
            float dx = center.x - point.x;
            float dz = center.z - point.z;
            return dx * dx + dz * dz;
        }
    }
}
