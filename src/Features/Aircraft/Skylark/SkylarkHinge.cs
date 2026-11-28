using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkHinge
    {
        private readonly Transform node;
        private readonly Quaternion rest;
        private readonly Vector3 restPosition, axis, slide;
        private readonly float angle;

        internal float Amount { get; private set; }

        internal SkylarkHinge(Transform aircraft, Transform node, Vector3 axis, float angle, Vector3 slide = default)
        {
            this.node = node;
            this.angle = angle;
            rest = node.localRotation;
            restPosition = node.localPosition;
            this.axis = node.parent.InverseTransformDirection(aircraft.TransformDirection(axis));
            this.slide = node.parent.InverseTransformVector(aircraft.TransformVector(slide));
        }

        internal bool Step(float target, float seconds, float deltaTime)
        {
            if (Amount == target) return false;
            Set(Mathf.MoveTowards(Amount, target, deltaTime / seconds));
            return true;
        }

        internal void Set(float target)
        {
            Amount = Mathf.Clamp01(target);
            node.localRotation = Quaternion.AngleAxis(angle * Amount, axis) * rest;
            node.localPosition = restPosition + slide * Amount;
        }
    }
}
