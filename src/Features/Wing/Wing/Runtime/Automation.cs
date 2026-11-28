#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    public static class Automation
    {
        public static Dictionary<string, object> Launch(Dictionary<string, object> args)
        {
            WingService wing = WingService.Instance;
            if (wing?.Selection == null || SpawnService.Instance == null) return Fail("Launch", "the wing is not active (no mission, or no formations loaded)");
            if (!(Arg(args, "leadUnit") is Aircraft lead) || lead.disabled) return Fail("Launch", "'lead' does not name a live aircraft");
            AircraftDefinition type = lead.definition;
            string typeName = Text(args, "type");
            if (typeName != null && (type = FindType(typeName)) == null) return Fail("Launch", $"no aircraft type '{typeName}'");
            int count = Number(args, "count", 2);
            if (count < 1 || count > FormationCatalog.MaxSlots) return Fail("Launch", $"count must be 1 to {FormationCatalog.MaxSlots}");
            string fieldName = Text(args, "field") ?? "nearest";
            List<Airbase> fields = WingService.FriendlyFields(lead);
            Airbase field = fieldName == "nearest" ? wing.FieldFor(lead, type)
                : fieldName == "carrier" ? fields.Find(a => a.AttachedAirbase)
                : fields.Find(a => string.Equals(a.name, fieldName, StringComparison.OrdinalIgnoreCase));
            if (field == null) return Fail("Launch", $"no friendly field '{fieldName}'; friendly: {string.Join(", ", fields.ConvertAll(a => a.name))}");
            string shape = Text(args, "shape");
            if (shape != null && FormationCatalog.Find(WingData.Formations, shape) == null) return Fail("Launch", $"no formation '{shape}'");
            wing.SetAnchor(lead);
            if (shape != null) wing.SetShape(shape);
            string spacingName = Text(args, "spacing");
            if (spacingName != null)
            {
                if (!TryPreset(spacingName, out SpacingPreset spacing)) return Fail("Launch", $"no spacing '{spacingName}'");
                wing.SetSpacing(spacing);
            }

            bool sandbox = !args.TryGetValue("sandbox", out object free) || !(free is bool b) || b;
            int launched = SpawnService.Instance.LaunchFromField(field, type, count, sandbox);
            WingLog.Logger.LogInfo($"[Automation] Launch: {launched} × {type.unitName} from {field.name}");
            return launched > 0 ? Ok("launched", launched) : Fail("Launch", "nothing launched; see the log");
        }

        public static Dictionary<string, object> Ground(Dictionary<string, object> args)
        {
            WingService wing = WingService.Instance;
            if (wing == null) return Fail("Ground", "the wing is not active");

            int grounded = 0, airborne = 0, flying = 0;
            foreach (WingMember m in wing.Members)
            {
                if (m.OnGround) grounded++;
                else airborne++;
                if (!m.OnGround && m.Aircraft != null && m.Aircraft.radarAlt > 30f) flying++;
            }
            var result = new Dictionary<string, object>
            {
                { "ok", true }, { "grounded", grounded }, { "airborne", airborne }, { "flying", flying },
                { "relocated", wing.Events.CountOf(WingEventKind.Relocated) },
                { "rerouted", wing.Events.CountOf(WingEventKind.Rerouted) },
                { "rolled", wing.Events.CountOf(WingEventKind.Rolling) },
                { "liftoffs", wing.Events.CountOf(WingEventKind.Airborne) },
                { "aborted", wing.Events.CountOf(WingEventKind.DepartureAborted) },
                { "landed", wing.Events.CountOf(WingEventKind.Landed) },
                { "landing_failed", wing.Events.CountOf(WingEventKind.LandingFailed) },
                { "parked", wing.Events.CountOf(WingEventKind.Parked) },
                { "reserved", wing.Events.CountOf(WingEventKind.Reserved) },
                { "serviced", wing.Events.CountOf(WingEventKind.Serviced) },
                { "native_switches_redirected", SwitchStateGuard.Redirected },
                { "bounces_held", BounceGuard.Held },
                { "ejections_blocked", EjectGuard.Blocked },
            };
            var members = new List<object>();
            foreach (WingMember m in wing.Members)
                members.Add(new Dictionary<string, object>
                {
                    { "number", m.Number },
                    { "phase", m.Ground != null ? m.Ground.Phase.ToString() : "air" },
                    { "stop", m.Ground != null ? m.Ground.Stop.ToString() : "" },
                    { "recovery", m.Recovery != null ? m.Recovery.Phase.ToString() : "" },
                    { "x", m.Last.Pos.X }, { "z", m.Last.Pos.Z }, { "alt", m.Last.RadarAlt },
                });
            result["members"] = members;
            WingLog.Logger.LogInfo($"[Automation] Ground: {grounded} on the ground, {airborne} airborne, " +
                                  $"{result["relocated"]} relocated, {result["rerouted"]} rerouted, {EjectGuard.Blocked} ejections blocked");
            return result;
        }

        public static Dictionary<string, object> Members(Dictionary<string, object> args)
        {
            WingService wing = WingService.Instance;
            if (wing == null) return Fail("Members", "the wing is not active");
            var ids = new Dictionary<string, object>();
            foreach (WingMember m in wing.Members) ids["w" + m.Number] = m.Aircraft;
            WingLog.Logger.LogInfo($"[Automation] Members: {ids.Count} ({string.Join(", ", ids.Keys)})");

            int matching = 0, liveryMatch = 0;
            bool custom = Text(args, "template") != null;
            var carried = new List<string>();
            foreach (WingMember m in wing.Members)
            {
                if (m.Released || m.Aircraft == null) continue;
                AircraftDefinition def = m.Aircraft.definition;
                string token = WingLoadoutTemplates.LiveryTokenOf(def);
                if (token != null && WingLoadoutTemplates.TokenOf(m.Aircraft.NetworkLiveryKey) == token) liveryMatch++;
                if (!custom) continue;
                LoadoutTemplateRecord template = WingLoadoutTemplates.CustomFor(def);
                if (template == null) continue;
                WingLoadoutCatalog.KeysOf(m.Aircraft.Networkloadout, carried);
                bool same = true;
                for (int i = 0; i < carried.Count && same; i++)
                    if (carried[i] != null && carried[i] != template.KeyAt(i)) same = false;
                if (same && carried.Exists(k => k != null)) matching++;
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "count", ids.Count }, { "pending", SpawnService.Instance?.Pending ?? 0 }, { "ids", ids },
                { "matching", matching }, { "livery_match", liveryMatch },
            };
        }

        public static Dictionary<string, object> Wmc(Dictionary<string, object> args)
        {
            Presentation.Wmc.WmcPanel panel = Presentation.Wmc.WmcPanel.Instance;
            if (panel == null) return Fail("Wmc", "the WMC is not installed");
            if (Arg(args, "close") is bool close && close)
            {
                SceneSingleton<DynamicMap>.i?.Minimize();
                return Ok("closed", true);
            }
            int tab = Number(args, "tab", WmcTabs.Roster), sub = Number(args, "sub", 0);
            panel.Open();
            panel.Show(tab);
            if (tab == WmcTabs.Roster) panel.Tactical?.ShowSub(sub);
            panel.Refresh();
            WingLog.Logger.LogInfo($"[Automation] Wmc: tab {tab} sub {sub} visible {panel.Visible}");
            return new Dictionary<string, object> { { "ok", true }, { "tab", tab }, { "sub", sub }, { "visible", panel.Visible } };
        }

        public static Dictionary<string, object> DumpFields(Dictionary<string, object> args)
        {
            string path = Text(args, "path") ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wingcommand-fields.json");
            List<AirbaseSample> samples = FieldRegistry.Samples();
            FieldRegistry.LogStates();
            System.IO.File.WriteAllText(path, AirbaseSample.ToDumpJson(MissionManager.CurrentMission?.Name, samples));
            WingLog.Logger.LogInfo($"[Automation] DumpFields: {samples.Count} fields to {path}");
            return Ok("path", path);
        }

        private static AircraftDefinition FindType(string name)
        {
            foreach (AircraftDefinition d in Encyclopedia.i.aircraft)
                if (d != null && string.Equals(d.unitName, name, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        private static bool TryPreset(string name, out SpacingPreset preset)
        {
            foreach (SpacingPreset p in (SpacingPreset[])Enum.GetValues(typeof(SpacingPreset)))
                if (string.Equals(p.ToString(), name, StringComparison.OrdinalIgnoreCase))
                {
                    preset = p;
                    return true;
                }
            preset = SpacingPreset.Standard;
            return false;
        }

        private static object Arg(Dictionary<string, object> args, string key) =>
            args != null && args.TryGetValue(key, out object v) ? v : null;

        private static string Text(Dictionary<string, object> args, string key) =>
            Arg(args, key) is object v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static int Number(Dictionary<string, object> args, string key, int fallback) =>
            Arg(args, key) is object v ? (int)Math.Round(Convert.ToDouble(v, CultureInfo.InvariantCulture)) : fallback;

        private static Dictionary<string, object> Ok(string key, object value) =>
            new Dictionary<string, object> { { "ok", true }, { key, value } };

        private static Dictionary<string, object> Fail(string hook, string error)
        {
            WingLog.Logger.LogWarning($"[Automation] {hook}: {error}");
            return AutomationArgs.Failed(error);
        }
    }
}
#endif
