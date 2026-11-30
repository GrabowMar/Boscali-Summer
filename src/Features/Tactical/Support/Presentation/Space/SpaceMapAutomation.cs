#if !PUBLIC_RELEASE
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // Sim hook for the space map overlay and the space ladder: open OPS on the SPACE tab, select a bird, drive the host fleet,
    // read what the map draws plus the host fleet and the wire-49 mirror.
    public static class SpaceMapAutomation
    {
        private static readonly float[] marked = new float[SpaceProgression.SlotCount];

        public static object Step(Dictionary<string, object> args)
        {
            args ??= new Dictionary<string, object>();
            string verb = args.TryGetValue("do", out object d) ? d as string : "read";
            var panel = MfdPages.Find(MfdSlots.Ops) as CallsPanel;
            SpaceMapLayer layer = SpaceMapLayer.Active;
            SpaceDesk desk = layer != null ? layer.Desk : null;
            SupportManager manager = SupportManager.Active;
            SpaceService space = manager != null ? manager.Space : null; // FindObjectOfType misses the mod's scene services
            FactionHQ hq = GameManager.GetLocalPlayer(out Player player) && player != null ? player.HQ : null;
            int request = -1;
            switch (verb)
            {
                case "open":
                    bool opened = MfdPages.Open(MfdSlots.Ops);
                    if (panel != null) panel.SelectTab(OpsTab.Space);
                    return new Dictionary<string, object> { ["opened"] = opened };
                case "bird":
                {
                    // "slot" selects that slot; legacy "kind" selects the first satellite of that payload.
                    int slot = Int(args, "slot", -1);
                    OpsStateData ops = manager != null && manager.OpsMirror.Known ? manager.OpsMirror.State : null;
                    if (slot < 0 && ops != null) slot = ops.KindSlot((BirdKind)Int(args, "kind", 0), SupportManager.MissionNow());
                    if (slot >= 0) desk?.FocusSlot?.Invoke(slot);
                    break;
                }
                case "select-pad":
                    desk?.FocusPad?.Invoke(Int(args, "pad", 0));
                    break;
                case "close":
                    if (panel != null) panel.SelectTab(OpsTab.Fronts);
                    break;
                case "pad":
                {
                    int pad = Int(args, "pad", -1);
                    if (manager == null) break;
                    if (args.TryGetValue("auto", out object auto)) request = manager.FrontSetAutoRebuild(pad, System.Convert.ToBoolean(auto));
                    else
                    {
                        bool point = args.ContainsKey("x") && args.ContainsKey("z");
                        request = manager.FrontQueue(Front.Space, ProgrammeId.UplinkSite, (byte)(pad < 0 ? 0 : pad + 1), point, Num(args, "x"), Num(args, "z"));
                    }
                    break;
                }
                case "launch":
                    if (manager != null)
                        request = manager.FrontQueue(Front.Space, ProgrammeId.LaunchSatellite,
                            GeoSpace.PackLaunch((BirdKind)Int(args, "kind", 1), (SatelliteBus)Int(args, "bus", (int)SatelliteBus.Wideband), Int(args, "pad", -1) + 1));
                    break;
                case "rehome":
                    if (manager != null) request = manager.FrontRehome(Int(args, "slot", 0), Int(args, "pad", 0));
                    break;
                case "deorbit":
                    if (manager != null) request = manager.FrontDeorbit(Int(args, "slot", 0));
                    break;
                case "kill-pad":
                    if (space != null && hq != null && GameAccess.IsServer()) request = space.DebugKillPad(hq, Int(args, "pad", 0)) ? 1 : 0;
                    break;
                case "fire":
                    if (space != null && hq != null && GameAccess.IsServer()) request = (int)space.DebugFire(hq, Int(args, "slot", 0));
                    break;
            }
            var read = new Dictionary<string, object>
            {
                ["request"] = request,
                ["mapUp"] = DynamicMap.mapMaximized,
                ["relief"] = ModuleServices.TryGet(out IMapProjection p) && p.IsActive,
                ["panelVisible"] = panel != null && panel.Visible,
                ["tab"] = panel != null ? panel.Tab.ToString() : "",
                ["layer"] = layer != null,
                ["rootShown"] = layer != null && layer.RootShown,
                ["marks"] = layer != null ? layer.ShownMarks : -1,
                ["ring"] = layer != null && layer.RingShown,
                ["deskActive"] = desk != null && desk.Active,
                ["bird"] = desk != null ? desk.Slot : -2,
                ["pad"] = desk != null ? desk.Pad : -2,
                ["pick"] = desk != null ? desk.Pick.ToString().ToUpperInvariant() : "",
                ["hostile"] = desk != null ? desk.Hostile : 0,
            };
            ReadFleet(read, space, hq, args.ContainsKey("mark"));
            ReadWire(read, manager, desk != null ? desk.Slot : -1);
            if (args.TryGetValue("key", out object key) && key is string k)
                return read.TryGetValue(k, out object one) ? one : null; // lets wait_until poll a single key
            Plugin.Logger?.LogInfo("[Support.SpaceSim] " + (args.TryGetValue("tag", out object tag) ? tag : verb) +
                " stage=" + read["stage"] + " alive=" + read["wireAlive"] + " dark=" + read["wireDark"] + " launching=" + read["wireLaunching"] +
                " arming=" + read["armingLeft"]);
            return read;
        }

        private static void ReadFleet(Dictionary<string, object> read, SpaceService space, FactionHQ hq, bool mark)
        {
            float now = SupportManager.MissionNow();
            read["now"] = now;
            SpaceFleet f = null;
            bool have = space != null && hq != null && space.TryGetFleet(hq, out f) && f != null;
            read["stage"] = have ? SpaceProgression.Stage(f, now).ToString().ToUpperInvariant() : "";
            read["next"] = have ? SpaceProgression.Next(f, now, new SpaceAsk(BirdKind.Radar, SatelliteBus.Wideband)) : "";
            read["armingLeft"] = have ? Mathf.Max(0f, f.ArmingUntil - now) : 0f;
            for (int n = 0; n < SpaceProgression.MaxPads; n++)
            {
                read["pad" + n + "State"] = have ? f.State(n).ToString().ToUpperInvariant() : "NONE";
                read["pad" + n + "Phase"] = have ? f.Pad(n).Phase.ToString().ToUpperInvariant() : "IDLE";
                read["pad" + n + "Load"] = have ? f.Load(n) : 0;
                read["pad" + n + "Auto"] = have && f.Pad(n).AutoRebuild;
            }
            for (int n = 0; n < SpaceProgression.SlotCount; n++)
            {
                FleetSat s = have ? f.Sat(n) : default;
                float recharge = have ? f.RechargeLeft(n, now) : 0f;
                read["slot" + n + "Phase"] = s.Phase.ToString().ToUpperInvariant();
                read["slot" + n + "Kind"] = s.Phase == SatPhase.None ? "" : SpaceProgression.Payload(s.Kind).Name;
                read["slot" + n + "Dark"] = have && f.Dark(n, now);
                read["slot" + n + "Grace"] = have && f.InGrace(n, now) ? s.DarkAt - now : 0f;
                read["slot" + n + "Handover"] = have && f.InHandover(n, now) ? s.HandoverUntil - now : 0f;
                read["slot" + n + "Recharge"] = recharge;
                // Recharge spent since the last read with "mark": ~0 while dark (paused), positive once relinked.
                read["slot" + n + "RechargeDrop"] = marked[n] - recharge;
                if (mark) marked[n] = recharge;
            }
        }

        private static void ReadWire(Dictionary<string, object> read, SupportManager manager, int slot)
        {
            OpsStateData ops = manager != null && manager.OpsMirror.Known ? manager.OpsMirror.State : null;
            read["wireAlive"] = ops != null ? (int)ops.AliveMask : 0;
            read["wireDark"] = ops != null ? (int)ops.DarkMask : 0;
            read["wireLaunching"] = ops != null ? (int)ops.LaunchingMask : 0;
            read["wireSites"] = ops != null ? ops.Sites.Count : 0;
            read["birdSlot"] = ops != null && slot >= 0 && slot < OpsWire.SlotCount && (ops.AliveMask & (1 << slot)) != 0 ? slot : -1;
        }

        private static int Int(Dictionary<string, object> args, string key, int fallback) =>
            args.TryGetValue(key, out object v) && v != null ? System.Convert.ToInt32(v) : fallback;

        private static float Num(Dictionary<string, object> args, string key) =>
            args.TryGetValue(key, out object v) && v != null ? System.Convert.ToSingle(v) : 0f;
    }
}
#endif
