using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private FrontService frontService;
        private readonly FrontMirror frontMirror = new FrontMirror();
        private MirrorFeed<FrontStateData> frontFeed;

        internal FrontService Fronts => frontService;

        internal void AttachFronts(FrontService service) => frontService = service;

        internal FrontMirror FrontMirror => frontMirror;

        internal MirrorFeed<FrontStateData> FrontFeed => frontFeed ??= new MirrorFeed<FrontStateData>(frontMirror, SpaceCommandKind.FrontSync);

        private static int Pack(Front front, int value) => (int)front | (value << 2);

        internal int FrontSetDirective(Front front, FrontDirective directive) =>
            FrontRules.IsValid(front, directive) ? SendSpace(SpaceCommandKind.FrontDirective, Pack(front, (int)directive), null) : 0;

        // kind = packed launch (GeoSpace.PackLaunch) for LaunchSatellite, pad choice 0 = AUTO .. 3 = PAD-3 for UplinkSite.
        internal int FrontQueue(Front front, ProgrammeId programme, byte kind = 0, bool hasPoint = false, float x = 0f, float z = 0f) =>
            FrontRules.BelongsTo(front, programme) && (programme == ProgrammeId.LaunchSatellite ? GeoSpace.TryUnpackLaunch(kind, out _, out _) : kind <= SpaceProgression.MaxPads)
                ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(front, (int)programme | (kind << 4)), hasPoint ? SofCodes.PackPoint(x, z) : 0 }) : 0;

        internal int FrontQueueAsat(int trackId, int padChoice = 0) =>
            trackId > 0 && padChoice >= 0 && padChoice <= SpaceProgression.MaxPads
                ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(Front.Space, (int)ProgrammeId.Asat | (padChoice << 4)), 0, trackId }) : 0;

        internal int AirIntercept(int trackId) => trackId > 0 ? SendSpace(SpaceCommandKind.AirIntercept, trackId, null) : 0;

        internal int FrontDonate(Front front, ushort row, int amount) =>
            amount > 0 && (int)front < FrontRules.FrontCount ? SendSpace(SpaceCommandKind.FrontDonate, 0, new[] { Pack(front, row), amount }) : 0;

        internal int MoveTruck(int truck, float x, float z) =>
            truck >= 0 ? SendSpace(SpaceCommandKind.TruckMove, 0, new[] { truck, SofCodes.PackPoint(x, z) }) : 0;

        private static bool ValidSlot(int slot) => slot >= 0 && slot < SpaceProgression.SlotCount;

        private static bool ValidPad(int pad) => pad >= 0 && pad < SpaceProgression.MaxPads;

        internal int RelocateBird(int slot, float u, float v) =>
            ValidSlot(slot) ? SendSpace(SpaceCommandKind.RelocateBird, 0, new[] { slot, GeoSpace.Pack(u, v) }) : 0;

        internal int FrontRephaseBird(int slot, bool advance) =>
            ValidSlot(slot) ? SendSpace(SpaceCommandKind.RephaseBird, 0, new[] { slot, advance ? 1 : 0 }) : 0;

        internal int FrontBookPass(int slot, float u, float v) =>
            ValidSlot(slot) ? SendSpace(SpaceCommandKind.BookPass, 0, new[] { slot, GeoSpace.Pack(u, v) }) : 0;

        internal int FrontCancelPass(int slot) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.CancelPass, slot, null) : 0;

        internal int FrontDeorbit(int slot) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.Deorbit, slot, null) : 0;

        internal int FrontSetAutoEvade(int slot, bool on) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.SetAutoEvade, 0, new[] { slot, on ? 1 : 0 }) : 0;

        internal int FrontRehome(int slot, int pad) => ValidSlot(slot) && ValidPad(pad) ? SendSpace(SpaceCommandKind.Rehome, 0, new[] { slot, pad }) : 0;

        internal int FrontSetAutoRebuild(int pad, bool on) => ValidPad(pad) ? SendSpace(SpaceCommandKind.SetAutoRebuild, 0, new[] { pad, on ? 1 : 0 }) : 0;
    }
}
