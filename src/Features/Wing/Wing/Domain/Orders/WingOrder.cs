using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Tasks;
namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal enum OrderKind : byte
    {
        FormUp, Task, Rtb, Refit, Engage, Attack, Splash, BreakOff, BogeyDope, ClearSix, LandHere, TakeOff, DeliverCargo,
        Rescue, EscortMe, EscortTarget, Release, Dismiss, Recruit, Call, SetShape, NextShape, NextFamily, SetSpacing, Stack,
        Afterburner, SetDoctrine, NextDoctrine, SkipLeg, RenameElement,

        Eject,

        SetOverride,

        Maneuver,

        Ecm,

        ClearDoctrine,
    }

    internal enum ScopeKind : byte { Wing, Element, Members }

    internal enum OrderSource : byte { Player, Plan, Rule }

    internal struct WingScope
    {
        public const int MaxMembers = 8, MaxElements = 4;
        public ScopeKind Kind;
        public int Element;
        public uint[] Members;

        public static WingScope Wing => default;
        public static WingScope OfElement(int element) => new WingScope { Kind = ScopeKind.Element, Element = element };
        public static WingScope OfMembers(params uint[] ids) => new WingScope { Kind = ScopeKind.Members, Members = ids };
    }

    internal sealed class WingOrder
    {
        public const int MaxUnits = 8, MaxText = 64;
        public OrderKind Kind;
        public WingScope Scope;
        public WingTask Task;
        public uint[] Units;
        public float Number;
        public string Text;
        public bool Flag;

        public CallSpec Call;
        public OrderSource Source;

        public TransitionReason Reason =>
            Source == OrderSource.Plan ? TransitionReason.Plan : Source == OrderSource.Rule ? TransitionReason.Rule : TransitionReason.Commanded;

        public static WingOrder Of(OrderKind kind, WingScope scope = default) => new WingOrder { Kind = kind, Scope = scope };

        public static WingOrder Tasked(WingTask task, WingScope scope = default) =>
            new WingOrder { Kind = OrderKind.Task, Task = task, Scope = scope };
    }
}
