#if !PUBLIC_RELEASE
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Runtime
{
    public static class OpsGuiAutomation
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static Dictionary<string, object> Gui(Dictionary<string, object> args)
        {
            FrontController fronts = Find<FrontController>();
            OpsFrontWindow window = fronts != null ? Field(fronts, "window") as OpsFrontWindow : null;
            string what = Text(args, "do") ?? "state";
            if (what == "release") { FrontPointer.Release(); return State(fronts, window); }
            if (window == null || !fronts.IsOpen) return Failure("OpsGuiAutomation", "Gui", "the front window is not open");
            switch (what)
            {
                case "press": return Press(fronts, window, (Text(args, "label") ?? "").ToUpperInvariant(), (int)Number(args, "nth", 0f));
                case "map": { Vector2 at = Aim(window, args); return MapClick(fronts, window, at.x, at.y); }
                case "drag": { Vector2 at = Aim(window, args); return Drag(fronts, window, at.x, at.y, Number(args, "du", 0.1f), Number(args, "dv", 0f), Mathf.Clamp((int)Number(args, "steps", 12f), 2, 600)); }
                case "wheel": { Vector2 at = Aim(window, args); return Wheel(fronts, window, at.x, at.y, Number(args, "delta", 1f)); }
                case "pic": return Picture(fronts, window, Number(args, "wheel", 0f), Number(args, "dx", 0f), Number(args, "dy", 0f), Mathf.Clamp((int)Number(args, "steps", 12f), 2, 600));
                case "esc": FrontPointer.Play(FrontPointer.Position, 0, 0f, true, ClickGap); FrontPointer.Play(FrontPointer.Position, 0); return State(fronts, window);
                case "audit": return Audit(fronts, window);
                case "cost": { Dictionary<string, object> c = State(fronts, window); OrbitRoom.PaneCost.Read(c); return c; }
                case "labels": return Labels(fronts, window);
                default: return State(fronts, window);
            }
        }

        private const float ClickGap = 0.45f;

        private static void Click(Vector2 at, int button = 1)
        {
            FrontPointer.Play(at, 0, 0f, false, ClickGap);
            for (int i = 0; i < 2; i++) FrontPointer.Play(at, 0);
            for (int i = 0; i < 2; i++) FrontPointer.Play(at, button);
            for (int i = 0; i < 2; i++) FrontPointer.Play(at, 0);
        }

        private static Dictionary<string, object> Press(FrontController fronts, OpsFrontWindow window, string label, int nth)
        {
            if (Room(window) is OrbitRoom)
            {
                switch (label)
                {
                    case "SATELLITES": label = "LAUNCH"; break;
                    case "DOWNLINK": window.ShowOrbitOperateForAutomation(); label = "OPEN DOWNLINK"; break;
                    case "RELOCATE": window.ShowOrbitOperateForAutomation(); label = "PLAN NEW TRACK"; break;
                    case "PLAN BURN": label = "PLAN NEW TRACK"; break;
                    case "CONFIRM BURN": label = "EXECUTE BURN"; break;
                    case "PICK STATION": label = "PICK CROSSING"; break;
                    case "BACK TO FLIGHT CONTROL": label = "RETURN TO WATCH"; break;
                }
            }
            List<AvHit> hits = Hits(window);
            AvHit target = null;
            int seen = 0;
            string words = "";
            for (int pass = 0; pass < 2 && target == null; pass++)
                foreach (AvHit h in hits)
                {
                    string w = Words(window, h);
                    if (pass == 0 ? w != label : !w.Contains(label)) continue;
                    if (seen++ < nth) continue;
                    target = h; words = w;
                    break;
                }
            Dictionary<string, object> r = State(fronts, window);
            r["found"] = target != null ? 1 : 0;
            if (target == null) { r["error"] = "no control reads '" + label + "'"; return r; }
            Vector2 at = Centre((RectTransform)target.transform);
            AvHit under = TopHit(hits, at);
            r["words"] = words;
            r["interactable"] = target.Interactable ? 1 : 0;
            r["covered"] = target.Interactable && under != target ? 1 : 0;
            if (target.Interactable && under != null && under != target) r["coveredBy"] = Describe(window, under);
            r["x"] = Mathf.RoundToInt(at.x); r["y"] = Mathf.RoundToInt(at.y);
            if (target.Interactable) Click(at);
            r["pressed"] = target.Interactable ? 1 : 0;
            return r;
        }

        private static Dictionary<string, object> MapClick(FrontController fronts, OpsFrontWindow window, float u, float v)
        {
            Dictionary<string, object> r = State(fronts, window);
            if (!MapScreen(window, u, v, out Vector2 at)) { r["error"] = "the active room has no map plate"; return r; }
            Click(at);
            r["x"] = Mathf.RoundToInt(at.x); r["y"] = Mathf.RoundToInt(at.y); r["u"] = u; r["v"] = v;
            return r;
        }

        private static Dictionary<string, object> Drag(FrontController fronts, OpsFrontWindow window, float u, float v, float du, float dv, int steps)
        {
            Dictionary<string, object> r = State(fronts, window);
            if (!MapScreen(window, u, v, out Vector2 a) || !MapScreen(window, u + du, v + dv, out Vector2 b)) { r["error"] = "the active room has no map plate"; return r; }
            FrontPointer.Play(a, 0);
            for (int i = 0; i <= steps; i++) FrontPointer.Play(Vector2.Lerp(a, b, i / (float)steps), 2);
            FrontPointer.Play(b, 0);
            return r;
        }

        private static Dictionary<string, object> Wheel(FrontController fronts, OpsFrontWindow window, float u, float v, float delta)
        {
            Dictionary<string, object> r = State(fronts, window);
            if (!MapScreen(window, u, v, out Vector2 at)) { r["error"] = "the active room has no map plate"; return r; }
            FrontPointer.Play(at, 0);
            FrontPointer.Play(at, 0, delta);
            FrontPointer.Play(at, 0);
            return r;
        }

        private static Dictionary<string, object> Picture(FrontController fronts, OpsFrontWindow window, float wheel, float dx, float dy, int steps)
        {
            Dictionary<string, object> r = State(fronts, window);
            if (!(Room(window) is OrbitRoom orbit) || !orbit.DownlinkAt(out Vector2 a)) { r["error"] = "no DOWNLINK picture on screen"; return r; }
            FrontPointer.Play(a, 0, 0f, false, ClickGap);
            if (wheel != 0f) { FrontPointer.Play(a, 0, wheel); FrontPointer.Play(a, 0); }
            if (dx != 0f || dy != 0f)
            {
                Vector2 b = a + new Vector2(dx, dy);
                FrontPointer.Play(a, 1);
                for (int i = 1; i <= steps; i++) FrontPointer.Play(Vector2.Lerp(a, b, i / (float)steps), 1);
                FrontPointer.Play(b, 0);
            }
            r["x"] = Mathf.RoundToInt(a.x); r["y"] = Mathf.RoundToInt(a.y);
            return r;
        }

        private static Dictionary<string, object> Audit(FrontController fronts, OpsFrontWindow window)
        {
            List<AvHit> hits = Hits(window);
            int enabled = 0, covered = 0, off = 0, column = 0;
            var notes = new List<object>(8);
            Transform shown = Field(window, "columnRoots") is RectTransform[] cols && Field(window, "lastView") is FrontRoomView lv && (int)lv.Front < cols.Length ? cols[(int)lv.Front] : null;
            foreach (AvHit h in hits)
            {
                if (!h.Interactable) continue;
                enabled++;
                if (shown != null && h.transform.IsChildOf(shown)) column++;
                Vector2 at = Centre((RectTransform)h.transform);
                if (at.x < 0f || at.y < 0f || at.x > Screen.width || at.y > Screen.height) { off++; if (notes.Count < 8) notes.Add("OFF " + Describe(window, h)); continue; }
                AvHit top = TopHit(hits, at);
                if (top == h) continue;
                covered++;
                if (notes.Count < 8) notes.Add(Describe(window, h) + " <- " + (top != null ? Describe(window, top) : "nothing"));
            }
            Dictionary<string, object> r = State(fronts, window);
            r["enabled"] = enabled; r["covered"] = covered; r["offscreen"] = off; r["column"] = column; r["notes"] = notes;
            return r;
        }

        private static Dictionary<string, object> Labels(FrontController fronts, OpsFrontWindow window)
        {
            var list = new List<object>(96);
            foreach (AvHit h in Hits(window)) if (list.Count < 96) list.Add((h.Interactable ? "" : "~") + Words(window, h));
            Dictionary<string, object> r = State(fronts, window);
            r["labels"] = list;
            return r;
        }

        private static Dictionary<string, object> State(FrontController fronts, OpsFrontWindow window)
        {
            var r = new Dictionary<string, object> { { "ok", true }, { "queued", FrontPointer.Pending } };
            if (fronts == null) return r;
            r["open"] = fronts.IsOpen ? 1 : 0;
            r["front"] = (int)fronts.Current;
            r["words"] = fronts.LastWords ?? "";
            r["selectedNode"] = Int(Field(fronts, "selectedNode"));
            r["selectedTeam"] = Int(Field(fronts, "selectedTeam"));
            r["selectedTarget"] = Int(Field(fronts, "selectedTarget"));
            if (Field(window, "lastView") is FrontRoomView lv)
            {
                int moving = 0;
                foreach (OrbitTrackView b in lv.Birds)
                {
                    if (!b.Own) continue;
                    if (b.Relocating) moving++;
                    r["collection" + (int)b.Kind] = (int)b.CollectionStatus;
                }
                r["birdsMoving"] = moving;
                for (int i = 0; i < lv.Shares.Length; i++) r["share" + i] = lv.Shares[i];
                r["queue"] = lv.Queue.Count;
                NetworkRoomView nw = lv.Network;
                int packing = 0;
                string grids = "";
                foreach (InfraTruckView t in nw.Trucks) { if (t.State == InfraState.Packing) packing++; grids += (grids.Length > 0 ? "," : "") + t.Name + " " + t.State + " " + t.Grid + " " + t.U.ToString("0.0000") + "/" + t.V.ToString("0.0000"); }
                r["trucks"] = grids;
                r["centersUp"] = nw.CentersUp; r["trucksUp"] = nw.TrucksUp; r["trucksPacking"] = packing; r["netGhosts"] = nw.Ghosts.Count;
                int own = 0, inReach = 0;
                foreach (NetNodeView nd in nw.Nodes) { if (nd.Own) own++; else if (nd.State == NetNodeState.InReach) inReach++; }
                r["netNodes"] = nw.Nodes.Count; r["netOwn"] = own; r["netInReach"] = inReach; r["netSession"] = nw.HasIntrusion ? 1 : 0; r["netHeld"] = nw.YourHeld;
                r["netHopping"] = nw.Hopping ? 1 : 0; r["netBreaches"] = nw.Breaches; r["netCanHop"] = nw.CanHop ? 1 : 0; r["netNext"] = nw.Dossier.Next ?? "";

                r["hopCase"] = nw.HasIntrusion ? 1 : inReach == 0 && (nw.SelectedId <= 0 || (nw.Dossier.Next ?? "").StartsWith("BLOCKED", System.StringComparison.Ordinal)) ? 2 : 0;
                r["netEnemy"] = nw.Nodes.Count - own;
                ShadowRoomView sv = lv.Shadow;
                int campsQueued = 0;
                foreach (SofCampView c in sv.Camps) if (c.State == InfraState.Building) campsQueued++;
                string teams = "";
                foreach (SofTeamView t in sv.Teams) teams += (teams.Length > 0 ? "," : "") + t.Callsign + " " + (t.Training ? "TRAINING" : t.State) + " v" + t.VerbOn + "/" + t.VerbOnLatched;
                r["sofActive"] = sv.Active ? 1 : 0; r["sofCamps"] = sv.CampsUp; r["sofCampsQueued"] = campsQueued; r["sofGhosts"] = sv.Ghosts.Count; r["sofTeams"] = sv.TeamsUp;
                r["sofCards"] = sv.Teams.Count; r["sofTeamList"] = teams; r["sofHeld"] = sv.Held.Count; r["sofFob"] = sv.Fob.State ?? "";

                r["sofTargets"] = sv.Targets.Count; r["sofAim"] = sv.SelectedTargetId != 0 ? sv.SelectedTargetId : sv.HasPoint ? -1 : 0; r["sofSendSlot"] = sv.SelectedSlot;
                r["sofSendWhy"] = sv.SendWhy ?? ""; r["sofField"] = sv.Field.Count; r["sofCrew"] = sv.Crew.Count; r["sofNear"] = sv.Near; r["sofCanSweep"] = sv.CanSweep ? 1 : 0;
                r["sofReason"] = sv.Reason ?? ""; r["sofMissions"] = sv.Missions.Count;
                if (Field(window, "tabOf") is int[] tabs && (int)lv.Front < tabs.Length) r["tab"] = tabs[(int)lv.Front];
            }
            object room = Room(window);
            if (room == null) return r;
            r["room"] = room.GetType().Name;
            r["enlarged"] = room is OrbitRoom orbit && orbit.Enlarged ? 1 : 0;
            if (room is OrbitRoom acq)
            {
                r["acquire"] = acq.AcquirePhase;
                r["downlink"] = acq.OperateDownlinkShown ? 1 : 0;
                r["launchCrossing"] = Field(room, "launchStation") is Vector2 ? 1 : 0;
                r["watchGridPicked"] = Field(room, "localAim") is Vector2 ? 1 : 0;
                r["watchTitle"] = (Field(room, "watchLabel") as TMP_Text)?.text ?? "";
                if (Field(room, "hasPass") is bool[] known && known.Length > 0) r["opticalForecast"] = known[0] ? 1 : 0;
            }
            r["selKind"] = Int(Field(room, "selKind"));
            r["relocating"] = Bool(Field(room, "relocating"));
            r["hasPending"] = Bool(Field(room, "hasPending"));
            r["padPick"] = Bool(Field(room, "padPick"));
            if (Field(room, "pick") is System.Enum netPick) { r["netPick"] = System.Convert.ToInt32(netPick); r["pickMiss"] = Field(room, "pickMiss") as string ?? ""; }
            if (Field(room, "filter") is System.Enum netFilter) { r["netFilter"] = System.Convert.ToInt32(netFilter); r["selOwn"] = Int(Field(room, "selOwn")); r["openNode"] = Int(Field(room, "lastOpen")); }
            if (room is ShadowRoom)
            {
                r["sofFilter"] = Int(Field(room, "targetFilter")); r["sofCanSend"] = Bool(Field(room, "canSend")); r["sofListCount"] = Int(Field(room, "listCount"));
                if (Field(room, "sendKind") is System.Enum kind) r["sofKind"] = System.Convert.ToInt32(kind);
            }
            if (Field(room, "plate") is FrontMapPlate plate)
            {
                r["zoom"] = plate.View.Zoom; r["centerU"] = plate.View.Center.x; r["centerV"] = plate.View.Center.y;
                Vector2 c = plate.Screen(plate.View.Center.x, plate.View.Center.y);
                r["centerX"] = Mathf.RoundToInt(c.x); r["centerY"] = Mathf.RoundToInt(c.y);
            }
            r["played"] = FrontPointer.Played; r["frame"] = Time.frameCount;
            { MapFrame tf = FrontController.Frame(); r["theatreW"] = tf.W; r["theatreH"] = tf.H; }
            r["lastWheel"] = FrontPointer.LastWheel; r["lastWheelFrame"] = FrontPointer.LastWheelFrame;
            r["lastWheelX"] = Mathf.RoundToInt(FrontPointer.LastWheelAt.x); r["lastWheelY"] = Mathf.RoundToInt(FrontPointer.LastWheelAt.y);
            return r;
        }

        private static object Room(OpsFrontWindow window)
        {
            if (window == null || !(Field(window, "rooms") is IFrontRoom[] rooms) || !(Field(window, "lastView") is FrontRoomView v)) return null;
            return rooms[(int)v.Front];
        }

        private static Vector2 Aim(OpsFrontWindow window, Dictionary<string, object> args)
        {
            string at = Text(args, "at");
            if (at == "center" && Field(Room(window), "plate") is FrontMapPlate plate) return plate.View.Center;
            if ((at == "base" || at == "foe" || at == "dc" || at == "truck" || at == "camp" || at == "held" || at == "target" || at == "team") && Field(window, "lastView") is FrontRoomView v)
            {
                Vector2 p = new Vector2(-1f, -1f);
                if (at == "base" || at == "foe") { foreach (MapAirbaseView a in v.Airbases) if (a.Side == (at == "base" ? AirbaseSide.Own : AirbaseSide.Enemy)) { p = new Vector2(a.U, a.V); break; } }
                else if (at == "camp") { foreach (SofCampView c in v.Shadow.Camps) if (c.State == InfraState.Up || c.State == InfraState.Damaged) { p = new Vector2(c.X, c.Y); break; } }
                else if (at == "held") { if (v.Shadow.Held.Count > 0) p = new Vector2(v.Shadow.Held[0].X, v.Shadow.Held[0].Y); }
                else if (at == "target") { if (v.Shadow.Targets.Count > 0) p = new Vector2(v.Shadow.Targets[0].X, v.Shadow.Targets[0].Y); }
                else if (at == "team") { foreach (SofTeamView t in v.Shadow.Teams) if (t.Present) { p = new Vector2(t.X, t.Y); break; } }
                else if (at == "dc") { foreach (InfraCenterView c in v.Network.Centers) if (c.State == InfraState.Up || c.State == InfraState.Damaged) { p = new Vector2(c.U, c.V); break; } }
                else foreach (InfraTruckView t in v.Network.Trucks) if (t.State == InfraState.Up || t.State == InfraState.Damaged) { p = new Vector2(t.U, t.V); break; }
                if (p.x >= 0f)
                {
                    MapFrame f = FrontController.Frame();
                    return p + new Vector2(Number(args, "east_km", 0f) * 1000f / f.W, -Number(args, "north_km", 0f) * 1000f / f.H);
                }
            }
            return new Vector2(Number(args, "u", 0.5f), Number(args, "v", 0.5f));
        }

        private static bool MapScreen(OpsFrontWindow window, float u, float v, out Vector2 at)
        {
            at = default;
            if (!(Field(Room(window), "plate") is FrontMapPlate plate)) return false;
            at = plate.Screen(u, v);
            return true;
        }

        private static List<AvHit> Hits(OpsFrontWindow window)
        {
            var hits = new List<AvHit>(160);
            window.Root.GetComponentsInChildren(false, hits);
            hits.RemoveAll(h => h == null || !h.isActiveAndEnabled);
            return hits;
        }

        private static AvHit TopHit(List<AvHit> hits, Vector2 at)
        {
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].Interactable && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)hits[i].transform, at, null)) return hits[i];
            return null;
        }

        private static Vector2 Centre(RectTransform t) => RectTransformUtility.WorldToScreenPoint(null, t.TransformPoint(t.rect.center));

        private static string Words(OpsFrontWindow window, AvHit h)
        {
            AvControl c = h.GetComponentInParent<AvControl>();
            if (c != null && c.transform == h.transform.parent) return Strip(c.Label);
            var sb = new StringBuilder();
            var rt = (RectTransform)h.transform;
            foreach (TMP_Text t in window.Root.GetComponentsInChildren<TMP_Text>(false))
            {
                if (string.IsNullOrEmpty(t.text) || !RectTransformUtility.RectangleContainsScreenPoint(rt, Centre(t.rectTransform), null)) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(Strip(t.text));
                if (sb.Length > 120) break;
            }
            return sb.ToString();
        }

        private static string Describe(OpsFrontWindow window, AvHit h)
        {
            string w = Words(window, h).Trim();
            if (w.Length > 0) return w;
            var t = (RectTransform)h.transform;
            Vector2 c = Centre(t);
            return (t.parent != null ? t.parent.name + "/" : "") + t.name + " @" + Mathf.RoundToInt(c.x) + "," + Mathf.RoundToInt(c.y) + " " + Mathf.RoundToInt(t.rect.width) + "x" + Mathf.RoundToInt(t.rect.height);
        }

        private static string Strip(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "").ToUpperInvariant();

        private static object Field(object o, string name) => o?.GetType().GetField(name, Any)?.GetValue(o);
        private static int Int(object o) => o is int i ? i : -1;
        private static int Bool(object o) => o is bool b ? (b ? 1 : 0) : -1;

        private static T Find<T>() where T : Object
        {
            T[] all = Resources.FindObjectsOfTypeAll<T>();
            return all.Length > 0 ? all[0] : null;
        }
    }
}
#endif
