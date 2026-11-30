using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        bool ISupportHost.StartCyberPerk(FactionHQ owner, SupportActionId package, GlobalPosition target, float power, float durationBonus) =>
            cyber != null && cyber.StartPerkEffect(owner, package, target, power, durationBonus);

        SupportResult ISupportHost.StartSofRecon(FactionHQ owner, GlobalPosition target, float power) =>
            sof != null ? sof.PerkRecon(owner, target, power) : SupportResult.NoCamp;

        SupportResult ISupportHost.StartSofSabotage(FactionHQ owner, GlobalPosition target, float power, out bool succeeded)
        {
            succeeded = false;
            return sof != null ? sof.PerkSabotage(owner, target, power, out succeeded) : SupportResult.NoCamp;
        }

        FrontSides ISupportHost.Facts(FactionHQ owner) => fronts.Facts(owner);

        int ISupportHost.BirdsCovering(FactionHQ owner, GlobalPosition at)
        {
            if (!TryGetSpaceStateCoarse(owner, out SpaceState state)) return 0;
            Vector2 span = TheaterFrame.Resolve();
            float now = MissionNow(), u = GeoSpace.U((float)at.x, span.x), v = GeoSpace.V((float)at.z, span.y);
            int kinds = 0; // distinct covering kinds (max 3), so SAT CAMERA's radius bonus does not scale with fleet size
            for (int slot = 0; slot < SpaceProgression.SlotCount; slot++)
            {
                if (!state.Linked(slot, now)) continue;
                GeoBird g = state.SlotGeo(slot);
                BirdKind kind = state.Fleet.Sat(slot).Kind;
                if (g.Covers(now, u, v, GeoSpace.Footprint(kind, g.Bus))) kinds |= 1 << (int)kind;
            }
            return (kinds & 1) + ((kinds >> 1) & 1) + ((kinds >> 2) & 1);
        }

        SupportResult ISupportHost.StartOverwatch(FactionHQ owner, GlobalPosition at, float radius, int units, float seconds, out int followed)
        {
            followed = 0;
            return space != null ? space.Overwatch(owner, at, radius, units, seconds, out followed) : SupportResult.CapabilityUnavailable;
        }

        SupportResult ISupportHost.StartSiphon(FactionHQ owner, float power, out int taken)
        {
            taken = 0;
            return frontService != null ? frontService.Siphon(owner, power, out taken) : SupportResult.CapabilityUnavailable;
        }

        SupportResult ISupportHost.StartDirectAction(Player pilot, GlobalPosition at, float power) =>
            sof != null ? sof.PerkDirectAction(pilot, at, power) : SupportResult.NoReadyTeam;
    }
}
