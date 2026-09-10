using System.Collections.Generic;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        private readonly Dictionary<uint, float> recentKills = new Dictionary<uint, float>(16);

        internal static float ExploitDuration(FactionHQ owner, float seconds, float ceiling) =>
            Active != null && owner != null && Active.HoldsAnyNode(owner) ? System.Math.Min(seconds * CyberPackages.ExploitDurationFactor, ceiling) : seconds;

        partial void ResetPackages() => recentKills.Clear();

        internal bool FirePackage(FactionHQ owner, TaskedLaunchJob job)
        {
            if (!factions.TryGetValue(owner, out FactionCyber f) || !CyberPackages.TryOfAction(job.Action, out PackageDef def)) return false;
            bool exploit = CyberRules.Exploit(def.Node);
            CyberEffect e = CyberPackages.Package(def, job.CallId, job.Aim.X, job.Aim.Z, f.Key, exploit, SupportManager.MissionNow());
            if (!f.Desk.Effects.Add(e)) return false;
            BlocksLive = true;
            Plugin.Logger?.LogInfo("[Support.Cyber] " + def.Label + " fired by " + job.Pilot + " at " + job.Aim.X.ToString("0") + "," + job.Aim.Z.ToString("0") + ".");
            return true;
        }

        private int perkEffectSerial;

        internal bool StartPerkEffect(FactionHQ owner, SupportActionId package, GlobalPosition at, float power, float durationBonus = 1f)
        {
            if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionCyber f) || !CyberPackages.TryOfAction(package, out PackageDef def)) return false;
            bool exploit = CyberRules.Exploit(def.Node);
            int id = -(1 + (perkEffectSerial++ & 0x3FFFFFFF));
            CyberEffect e = CyberPackages.Package(def, id, (float)at.x, (float)at.z, f.Key, exploit, SupportManager.MissionNow(), power, durationBonus);
            if (!f.Desk.Effects.Add(e)) return false;
            BlocksLive = true;
            Plugin.Logger?.LogInfo("[Support.Cyber] " + def.Label + " perk at " + ((float)at.x).ToString("0") + "," + ((float)at.z).ToString("0") + " for " + ((int)(e.Until - SupportManager.MissionNow())) + " s.");
            return true;
        }

        internal void NoteKill(Unit target)
        {
            if (!GameAccess.IsServer() || factions.Count == 0 || target == null || target.NetworkHQ == null || target.persistentID.Id == 0) return;
            float now = SupportManager.MissionNow();
            if (recentKills.TryGetValue(target.persistentID.Id, out float at) && now - at < 5f) return;
            foreach (var pair in factions)
            {
                FactionCyber f = pair.Value;
                if (f.Owner == target.NetworkHQ) continue;
                foreach (CyberIntrusion x in f.Desk.Network.Active)
                    foreach (HeldNode h in x.Held)
                        if (f.Desk.Ids.TryKey(h.NodeId, out NodeKind kind, out uint key) && key == target.persistentID.Id && kind != NodeKind.Relay)
                        {
                            if (recentKills.Count > 64) recentKills.Clear();
                            recentKills[target.persistentID.Id] = now;
                            manager.CyberAssist(f.Owner, x.Operator, 5f);
                            return;
                        }
            }
        }
    }
}
