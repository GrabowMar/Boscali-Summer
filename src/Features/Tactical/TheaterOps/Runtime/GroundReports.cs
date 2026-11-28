using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal sealed class GroundFactionStats
    {
        internal float MaxContactDwell;

        internal int Rekeys, EffortSwaps;

        internal int Ungrouped, SupportSeen, SupportNavigating;
    }

    internal readonly struct GroundMemberReport
    {
        internal readonly GroundVehicle Vehicle;

        internal readonly int GroupId; internal readonly bool OnEffort;

        internal readonly bool HasStaged; internal readonly float StagedX, StagedZ;

        internal readonly float AnsweredAgo, AnswerX, AnswerZ;

        internal readonly bool Support;

        internal readonly float StageAge;

        internal readonly bool Frozen;

        internal GroundMemberReport(GroundVehicle vehicle, int groupId, bool onEffort, bool hasStaged, float stagedX, float stagedZ,
            float answeredAgo, float answerX, float answerZ, bool support, float stageAge, bool frozen)
        { Vehicle = vehicle; GroupId = groupId; OnEffort = onEffort; HasStaged = hasStaged; StagedX = stagedX; StagedZ = stagedZ;
          AnsweredAgo = answeredAgo; AnswerX = answerX; AnswerZ = answerZ; Support = support; StageAge = stageAge; Frozen = frozen; }
    }

    internal readonly struct GroundGroupReport
    {
        internal readonly int Id; internal readonly string Key; internal readonly GroundStage Stage;

        internal readonly bool OnEffort, FromDepot, Usable;

        internal readonly int Alive, Formed;

        internal readonly float X, Z, TargetX, TargetZ, FixX, FixZ;

        internal readonly float StageAge, BornAgo, FirstOnEffortAfter;

        internal GroundGroupReport(int id, string key, GroundStage stage, bool onEffort, bool fromDepot, bool usable,
            int alive, int formed, float x, float z, float targetX, float targetZ, float fixX, float fixZ,
            float stageAge, float bornAgo, float firstOnEffortAfter)
        { Id = id; Key = key; Stage = stage; OnEffort = onEffort; FromDepot = fromDepot; Usable = usable; Alive = alive; Formed = formed;
          X = x; Z = z; TargetX = targetX; TargetZ = targetZ; FixX = fixX; FixZ = fixZ;
          StageAge = stageAge; BornAgo = bornAgo; FirstOnEffortAfter = firstOnEffortAfter; }
    }
}
