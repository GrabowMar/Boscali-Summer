namespace BoscaliSummer.Features.Support.Runtime
{
    internal readonly struct ActiveStrikeInfo
    {
        public readonly int RequestId;
        public readonly SupportActionId ActionId;
        public readonly GlobalPosition Target;
        public readonly float Radius;
        public readonly float ImpactTime;
        public readonly float ExpiryTime;

        public readonly float StartTime;

        public ActiveStrikeInfo(
            int requestId, SupportActionId actionId, GlobalPosition target,
            float radius, float impactTime, float expiryTime, float startTime)
        {
            RequestId = requestId;
            ActionId = actionId;
            Target = target;
            Radius = radius;
            ImpactTime = impactTime;
            ExpiryTime = expiryTime;
            StartTime = startTime;
        }

        public bool IsActive(float now) => now < ExpiryTime;
    }
}
