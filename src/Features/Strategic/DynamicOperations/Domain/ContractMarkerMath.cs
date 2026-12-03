using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal readonly struct ContractCard
    {
        public readonly int Id;
        public readonly string Title;
        public readonly string Family;
        public readonly string Status;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Radius;
        public readonly float Seconds;
        public readonly float Progress;
        public readonly string NextAction;
        public readonly string Blocker;
        public readonly string PhaseTitle;
        public readonly bool IsOffered;
        public readonly bool LastKnown;
        private readonly string titleLine;

        public readonly bool HasMarker;

        private ContractCard(SecondaryObjectiveView view)
        {
            Id = view.Id;
            IsOffered = view.IsOffered;
            LastKnown = view.Tasking?.Contact == ObjectiveContact.LastKnown;
            Title = string.IsNullOrEmpty(view.Title) ? "SECONDARY OBJECTIVE" : view.Title;
            Family = OperationTitles.FamilyFor(view.Title);
            Status = view.Status ?? string.Empty;
            HasMarker = view.HasMarker && float.IsFinite(view.X) && float.IsFinite(view.Z);
            X = HasMarker ? view.X : 0f;
            Y = HasMarker && float.IsFinite(view.Y) ? view.Y : 0f;
            Z = HasMarker ? view.Z : 0f;
            Radius = float.IsFinite(view.Radius) && view.Radius > 0f ? view.Radius : 0f;
            Seconds = float.IsFinite(view.SecondsRemaining) ? view.SecondsRemaining : 0f;
            Progress = float.IsFinite(view.Progress) ? view.Progress : 0f;
            NextAction = view.Tasking?.NextAction ?? string.Empty;
            Blocker = view.Tasking?.Blocker ?? string.Empty;
            int phase = view.Tasking?.CurrentPhase ?? -1;
            PhaseTitle = phase >= 0 ? view.Tasking.Phases[phase].Title : string.Empty;
            titleLine = OperationMarkerCopy.Title(Id, Title);
        }

        public static bool TryRead(SecondaryObjectiveView view, out ContractCard card, bool includeOffers = false)
        {
            card = default;
            if (view == null || !(view.IsActive || includeOffers && view.IsOffered)) return false;
            card = new ContractCard(view);
            return true;
        }

        public MarkerTone Tone => OperationMarkerCopy.Tone(Status, Seconds);

        public float MarkerHeight(float groundY) => System.Math.Max(Y, groundY) + 12f;

        public bool Returning => OperationMarkerCopy.Returning(Status);

        public bool Inside(float distance) =>
            HasMarker && Radius > 0f && float.IsFinite(distance) && distance <= Radius;

        public string TitleLine => titleLine ?? OperationMarkerCopy.Title(Id, Title);

        public string Detail(float distance, bool metric) => OperationMarkerCopy.Detail(
            Family, distance, Radius, Seconds, Progress,
            OperationMarkerCopy.Field(Inside(distance), Returning), metric);

        public override string ToString() => Id + " " + Title;
    }

    internal static class ContractMarkerMath
    {
        public static float Distance(float ax, float az, float bx, float bz) => Scalar.Distance2D(ax, az, bx, bz);

        public static float PixelsPerMetre(float viewportHeight, float fieldOfViewDegrees, float distance)
        {
            if (!float.IsFinite(viewportHeight) || viewportHeight <= 0f) return 0f;
            if (!float.IsFinite(distance) || distance <= 0f) return 0f;
            if (!float.IsFinite(fieldOfViewDegrees) || fieldOfViewDegrees <= 0f) return 0f;
            double half = fieldOfViewDegrees * 0.5 * System.Math.PI / 180.0;
            double tan = System.Math.Tan(half);
            if (tan <= 0.0001) return 0f;
            return (float)(viewportHeight * 0.5 / (distance * tan));
        }

        public static bool TryClampToBox(float x, float y, float halfWidth, float halfHeight,
            out float clampedX, out float clampedY)
        {
            clampedX = Scalar.Clamp(x, -halfWidth, halfWidth);
            clampedY = Scalar.Clamp(y, -halfHeight, halfHeight);
            return clampedX != x || clampedY != y;
        }

        public static bool TryEdgePoint(float dirX, float dirY, float halfWidth, float halfHeight,
            out float x, out float y)
        {
            x = 0f;
            y = 0f;
            if (!float.IsFinite(dirX) || !float.IsFinite(dirY)) return false;
            if (dirX == 0f && dirY == 0f) return false;
            if (halfWidth <= 0f || halfHeight <= 0f) return false;

            float scaleX = dirX == 0f ? float.MaxValue : halfWidth / System.Math.Abs(dirX);
            float scaleY = dirY == 0f ? float.MaxValue : halfHeight / System.Math.Abs(dirY);
            float scale = System.Math.Min(scaleX, scaleY);
            if (!float.IsFinite(scale)) return false;
            x = dirX * scale;
            y = dirY * scale;
            return true;
        }
    }
}
