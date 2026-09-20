using UnityEngine;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class TargetReadout
    {
        private Unit target, named;
        private float lastRange, lastTime;
        private string name;

        public bool Read(Aircraft aircraft, out Unit unit, out float range, out float closure)
        {
            unit = null;
            range = closure = float.NaN;
            if (aircraft == null || aircraft.weaponManager == null) { target = null; return false; }
            var targets = aircraft.weaponManager.GetTargetList();
            if (targets == null || targets.Count == 0 || targets[0] == null) { target = null; return false; }
            unit = targets[0];
            range = Vector3.Distance(aircraft.transform.position, unit.transform.position);
            float now = Time.unscaledTime;
            if (ReferenceEquals(unit, target) && now > lastTime + 0.05f) closure = (lastRange - range) / (now - lastTime);
            target = unit;
            lastRange = range;
            lastTime = now;
            return true;
        }

        public static float Aspect(Aircraft own, Unit unit)
        {
            if (own == null || !(unit is Aircraft target)) return float.NaN;
            Vector3 toUs = own.transform.position - target.transform.position;
            toUs.y = 0f;
            Vector3 tail = -target.transform.forward;
            tail.y = 0f;
            if (toUs.sqrMagnitude < 1f || tail.sqrMagnitude < 1e-4f) return float.NaN;
            float angle = Vector3.Angle(tail, toUs);
            return Vector3.Cross(tail, toUs).y > 0f ? -angle : angle;
        }

        public string NameOf(Unit unit)
        {
            if (unit == null) return null;
            if (!ReferenceEquals(unit, named))
            {
                named = unit;
                name = unit.definition != null && !string.IsNullOrEmpty(unit.definition.unitName) ? unit.definition.unitName.ToUpperInvariant() : "TGT";
            }
            return name;
        }

        public void Release()
        {
            target = named = null;
            name = null;
        }
    }
}
