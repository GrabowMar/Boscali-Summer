using NuclearOption.Networking;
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

        internal FrontResult RunFrontVerb(Player player, in SpaceCommand command) =>
            frontService != null ? frontService.Verb(player, command) : new FrontResult(FrontOutcome.Unavailable);

        private static int Pack(Front front, int value) => (int)front | (value << 2);

        internal int FrontSetDirective(Front front, FrontDirective directive) =>
            FrontRules.IsValid(front, directive) ? SendSpace(SpaceCommandKind.FrontDirective, Pack(front, (int)directive), null) : 0;

        internal int FrontSetFocus(Front front, float x, float z) =>
            SendSpace(SpaceCommandKind.FrontFocus, 0, new[] { Pack(front, 0), SofCodes.PackPoint(x, z) });

        internal int FrontQueue(Front front, ProgrammeId programme, byte kind = 0, bool hasPoint = false, float x = 0f, float z = 0f) =>
            FrontRules.BelongsTo(front, programme) && (programme == ProgrammeId.LaunchSatellite ? GeoSpace.TryUnpackLaunch(kind, out _, out _) : kind <= 3)
                ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(front, (int)programme | (kind << 4)), hasPoint ? SofCodes.PackPoint(x, z) : 0 }) : 0;

        internal int FrontQueueAsat(int trackId) => trackId > 0
            ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(Front.Space, (int)ProgrammeId.Asat), 0, trackId }) : 0;

        internal int FrontDonate(Front front, ushort row, int amount) =>
            amount > 0 && (int)front < FrontRules.FrontCount ? SendSpace(SpaceCommandKind.FrontDonate, 0, new[] { Pack(front, row), amount }) : 0;

        internal int MoveTruck(int truck, float x, float z) =>
            truck >= 0 ? SendSpace(SpaceCommandKind.TruckMove, 0, new[] { truck, SofCodes.PackPoint(x, z) }) : 0;

        internal int RelocateBird(int bird, float u, float v) =>
            bird < 0 || bird >= SpaceRules.BirdCount ? 0 : SendSpace(SpaceCommandKind.RelocateBird, 0, new[] { bird, GeoSpace.Pack(u, v) });

        internal int FrontRephaseBird(int bird, bool advance) => bird < 0 || bird >= SpaceRules.BirdCount ? 0
            : SendSpace(SpaceCommandKind.RephaseBird, 0, new[] { bird, advance ? 1 : 0 });

        internal int FrontBookPass(int bird, float u, float v) => bird < 0 || bird >= OrbitCollection.SensorCount ? 0
            : SendSpace(SpaceCommandKind.BookPass, 0, new[] { bird, GeoSpace.Pack(u, v) });

        internal int FrontCancelPass(int bird) => bird < 0 || bird >= OrbitCollection.SensorCount ? 0
            : SendSpace(SpaceCommandKind.CancelPass, bird, null);
    }
}
