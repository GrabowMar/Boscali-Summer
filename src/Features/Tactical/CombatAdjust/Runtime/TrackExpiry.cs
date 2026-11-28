using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.CombatAdjust.Domain;

namespace BoscaliSummer.Features.CombatAdjust.Runtime
{
    internal sealed class TrackExpiry
    {
        private readonly List<PersistentID> due = new List<PersistentID>();
        private readonly HashSet<uint> engaged = new HashSet<uint>();

        public void Sweep(float now, float expirySeconds, MissileBook book)
        {
            engaged.Clear();
            foreach (Missile m in book.Live)
            {
                if (m == null) continue;
                if (m.targetID.IsValid) engaged.Add(m.targetID.Id);

                if (book.TryGet(m, out MissileBook.Entry e) && e.LastTarget.IsValid) engaged.Add(e.LastTarget.Id);
            }
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null) continue;
                due.Clear();
                foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
                {
                    TrackingInfo info = kv.Value;
                    if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit.NetworkHQ == hq) continue;
                    bool busy = info.missileAttacks > 0 || info.attackers > 0 || engaged.Contains(kv.Key.Id);
                    if (TrackFog.Expired(CombatUnits.ClassOf(unit), now - info.lastSpottedTime, expirySeconds, busy)) due.Add(kv.Key);
                }
                foreach (PersistentID id in due) Forget(hq, id);
            }
        }

        private void Forget(FactionHQ hq, PersistentID id)
        {
            if (!UnitRegistry.TryGetUnit(id, out Unit unit) || unit == null) return;
            unit.onDisableUnit -= hq.DeregisterTrackedUnit;
            unit.onChangeFaction -= hq.HQ_OnUnitChangeFaction;
            hq.DeregisterTrackedUnit(unit);
            CombatStats.Expired++;
            DropUi(hq, unit);
        }

        private void DropUi(FactionHQ hq, Unit unit)
        {
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map == null || map.HQ != hq) return;
                if (map.iconLookup.TryGetValue(unit, out UnitMapIcon icon) && icon != null) icon.UnitMapIcon_OnUnitDisabled(unit);
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                if (hud != null && hud.markerLookup.TryGetValue(unit, out HUDUnitMarker marker) && marker != null)
                    marker.HUDIcon_OnDisableUnit(unit);
            }
            catch (Exception e) { PatchGuard.Report("CombatAdjust.ExpiryUi", e); }
        }
    }

    internal static class CombatUnits
    {
        public static MoverClass ClassOf(Unit u) =>
            u is Aircraft || u is Missile ? MoverClass.Air :
            u is Ship ? MoverClass.Ship :
            u is GroundVehicle || u is PilotDismounted ? MoverClass.Ground :
            MoverClass.Static;
    }
}
