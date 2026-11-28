#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Features.CockpitControls.Domain;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    public static class AceRadialAutomation
    {
        public static Dictionary<string, object> Menu(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")))
                return Failure("AceRadialAutomation", "Menu", "requires a nomodkit scenario");
            string id = Text(args, "category") ?? "view";
            MenuModel model;
            try { model = MenuGame.Build(); }
            catch (Exception e) { return Failure("AceRadialAutomation", "Menu", "catalog threw: " + e.Message); }
            MenuCategory category = model.Category(id);
            var entries = new List<object>();
            if (category != null)
                foreach (MenuRow row in category.Rows)
                    entries.Add(new Dictionary<string, object>
                    {
                        { "id", row.Id },
                        { "label", row.Label },
                        { "state", row.State },
                        { "blocked", row.IsBlocked },
                        { "hold", row.NeedsHold },
                    });
            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "category_found", category != null },
                { "available", category != null && category.Available },
                { "badge", category?.Badge ?? "" },
                { "count", entries.Count },
                { "categories", model.Categories.Count },
                { "entries", entries },
            };
            Debug.Log("[AceRadialAutomation] Menu: " + id + " rows=" + entries.Count);
            return result;
        }

        private static int chaffHeard, chaffDazzled, threatsGone, ammoAtPress;
        private static float threatMiss = -1f;
        private static bool listening;

        public static Dictionary<string, object> Chaff(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")))
                return Failure("AceRadialAutomation", "Chaff", "requires a nomodkit scenario");
            ChaffDispenser chaff = ChaffDispenser.Instance;
            if (chaff == null) return Failure("AceRadialAutomation", "Chaff", "no dispenser service");
            if (!listening)
            {
                listening = true;

                Application.logMessageReceived += (text, _, __) =>
                {
                    if (text == null || !text.StartsWith("Target chaff angle", StringComparison.Ordinal)) return;
                    chaffHeard++;
                    if (text.EndsWith("True", StringComparison.Ordinal)) chaffDazzled++;
                };
            }
            string action = Text(args, "action") ?? "status";
            if (action == "pop") chaff.Pop();
            GameManager.GetLocalAircraft(out Aircraft own);
            CountermeasureManager cm = own != null ? own.countermeasureManager : null;

            if (cm != null && action == "press") { ammoAtPress = chaff.Ammo; own.Countermeasures(true, cm.activeIndex); }
            for (int i = 0; cm != null && action == "chaffsel" && !chaff.Selected && i < 8; i++) cm.NextCountermeasure();
            if (cm != null && action == "release") own.Countermeasures(false, cm.activeIndex);
            if (cm != null && action == "next") cm.NextCountermeasure();
            if (cm != null && action == "flares") cm.PopFlares();
            float flareMin = 0f;
            var flares = UnityEngine.Object.FindObjectsOfType<IRFlare>();
            foreach (IRFlare f in flares)
                foreach (ParticleSystemRenderer r in f.GetComponentsInChildren<ParticleSystemRenderer>())
                    flareMin = Mathf.Max(flareMin, r.minParticleSize);
            int blooms = 0;
            foreach (RadarChaff bundle in UnityEngine.Object.FindObjectsOfType<RadarChaff>())
            {
                Transform bloom = bundle.transform.Find("Bloom");
                if (bloom != null) blooms += bloom.GetComponent<ParticleSystem>().particleCount;
            }
            if (action == "threat")
            {
                string error = Threat(Number(args, "range", 6000f));
                if (error != null) return Failure("AceRadialAutomation", "Chaff", error);
            }
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "fitted", chaff.Fitted },
                { "ammo", chaff.Ammo },
                { "max", chaff.MaxAmmo },
                { "selected", chaff.Selected },
                { "spentSincePress", ammoAtPress - chaff.Ammo },
                { "active", cm != null && cm.activeIndex != byte.MaxValue ? cm.GetActiveCountermeasure()?.displayName ?? "" : "" },
                { "trigger", own != null && own.countermeasureTrigger },
                { "flares", flares.Length },
                { "flareMin", flareMin },
                { "blooms", blooms },
                { "bundles", UnityEngine.Object.FindObjectsOfType<RadarChaff>().Length },
                { "heard", chaffHeard },
                { "dazzled", chaffDazzled },
                { "seduced", ChaffDispenser.Seduced },
                { "threatsGone", threatsGone },
                { "miss", threatMiss },
            };
        }

        private static string Threat(float range)
        {
            if (!GameManager.GetLocalAircraft(out Aircraft player) || player == null) return "no seated player";
            Aircraft bandit = null;
            foreach (Aircraft a in UnitRegistry.allAircraft)
                if (a != null && !a.disabled && a.NetworkHQ != null && a.NetworkHQ != player.NetworkHQ) { bandit = a; break; }
            if (bandit == null) return "no hostile aircraft to own the missile";
            MissileDefinition radar = null;
            foreach (MissileDefinition m in Resources.FindObjectsOfTypeAll<MissileDefinition>())
                if (m != null && m.unitPrefab != null && m.jsonKey != null && m.jsonKey.StartsWith("AAM", StringComparison.Ordinal) && m.unitPrefab.GetComponent<ARHSeeker>() != null) { radar = m; break; }
            if (radar == null) return "no radar air-to-air missile";
            Transform t = player.transform;
            Vector3 from = t.position + t.right * range + Vector3.up * 100f;
            Missile shot = NetworkSceneSingleton<Spawner>.i.SpawnMissile(radar, from, Quaternion.LookRotation(t.position - from), (t.position - from).normalized * 600f, player, bandit);
            shot.onDisableUnit += _ =>
            {
                threatsGone++;
                if (player != null) threatMiss = FastMath.Distance(shot.GlobalPosition(), player.GlobalPosition());
            };
            return null;
        }
    }
}
#endif
