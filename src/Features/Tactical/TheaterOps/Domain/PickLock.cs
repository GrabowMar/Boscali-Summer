using BoscaliSummer.Core.Contracts;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal static class PickLock
    {
        internal static TheaterCommandCode? Check(bool pickedByStaff, float now, float lockUntil, ulong pickedById, ulong actorId, out float secondsLeft)
        {
            secondsLeft = 0f;
            if (pickedByStaff || actorId == pickedById || !(now < lockUntil)) return null;
            secondsLeft = lockUntil - now;
            return TheaterCommandCode.Locked;
        }
    }
}
