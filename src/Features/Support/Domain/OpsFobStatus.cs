using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>One FOB module as <see cref="OpsFobStatus"/> reads it: its truck is parked, still driving in, or gone.</summary>
internal readonly struct OpsFobModule
{
    public readonly OpsModule Module;
    /// <summary>The module is up: its truck is parked, or out on a mission.</summary>
    public readonly bool Standing;
    /// <summary>The truck is still driving in.</summary>
    public readonly bool Inbound;
    /// <summary>Game time an inbound truck should park; 0 = not known.</summary>
    public readonly float Eta;

    public OpsFobModule(OpsModule module, bool standing, bool inbound, float eta)
    {
        Module = module;
        Standing = standing;
        Inbound = inbound;
        Eta = eta;
    }
}

/// <summary>
/// What a FOB is doing right now, read from its modules: the one answer the OPS page and the map marker share.
/// A module that is neither standing nor inbound is lost (it keeps its slot until it is rebuilt).
/// </summary>
internal readonly struct OpsFobStatus
{
    public readonly WarOpsBasePhase Phase;
    /// <summary>Core steps standing in a row from the first (0-3), as the host counts them for the doctrine.</summary>
    public readonly byte StandingCore;
    /// <summary>Modules up, and trucks still driving in.</summary>
    public readonly byte Standing, Inbound;
    /// <summary>Game times the first and the last inbound truck should park; 0 = none known.</summary>
    public readonly float FirstEta, LastEta;

    private OpsFobStatus(WarOpsBasePhase phase, byte standingCore, byte standing, byte inbound, float firstEta, float lastEta)
    {
        Phase = phase;
        StandingCore = standingCore;
        Standing = standing;
        Inbound = inbound;
        FirstEta = firstEta;
        LastEta = lastEta;
    }

    /// <summary>A base that is moving is Moving whatever its trucks are doing; otherwise it is online once anything is up.</summary>
    public static OpsFobStatus Read(IReadOnlyList<OpsFobModule> modules, bool moving)
    {
        int coreUp = 0;
        byte standing = 0, inbound = 0;
        float first = 0f, last = 0f;
        for (int i = 0; modules != null && i < modules.Count; i++)
        {
            OpsFobModule m = modules[i];
            if (m.Standing)
            {
                standing++;
                ref readonly OpsModuleDef d = ref OpsDoctrine.Def(m.Module);
                if (d.IsCore) coreUp |= 1 << d.Level;
            }
            else if (m.Inbound)
            {
                inbound++;
                if (!(m.Eta > 0f)) continue;
                if (first <= 0f || m.Eta < first) first = m.Eta;
                if (m.Eta > last) last = m.Eta;
            }
        }

        byte core = 0;
        while (core < OpsDoctrine.MaxLevel && (coreUp & (1 << (core + 1))) != 0) core++;
        WarOpsBasePhase phase = moving ? WarOpsBasePhase.Moving
            : standing > 0 ? WarOpsBasePhase.Online
            : inbound > 0 ? WarOpsBasePhase.SettingUp
            : WarOpsBasePhase.Wrecked;
        return new OpsFobStatus(phase, core, standing, inbound, first, last);
    }

    /// <summary>Seconds from <paramref name="now"/> until a game time, never negative; 0 when the time is unknown.</summary>
    public static float Remaining(float gameTime, float now) => gameTime > 0f && gameTime > now ? gameTime - now : 0f;
}
