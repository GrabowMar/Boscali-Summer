namespace BoscaliSummer.Features.Wing.Domain.Ui
{
    internal readonly struct WingMapPresentation
    {
        public enum OutlineKind { None, Member, Target, Downed }

        public OutlineKind Outline { get; }
        public bool CommandBrackets { get; }

        private WingMapPresentation(OutlineKind outline, bool commandBrackets)
        {
            Outline = outline;
            CommandBrackets = commandBrackets;
        }

        public static WingMapPresentation Resolve(bool isWingMember, bool isWingTarget,
            bool highlightWing, bool highlightTargets, bool tacticalActive, bool commandSelected,
            bool isDowned = false)
        {
            OutlineKind outline = isDowned
                ? OutlineKind.Downed
                : isWingMember
                ? (highlightWing ? OutlineKind.Member : OutlineKind.None)
                : (isWingTarget && highlightTargets ? OutlineKind.Target : OutlineKind.None);
            return new WingMapPresentation(outline,
                isWingMember && tacticalActive && commandSelected);
        }
    }
}
