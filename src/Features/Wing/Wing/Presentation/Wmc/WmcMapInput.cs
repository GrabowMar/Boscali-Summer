using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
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
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;


#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcMapInput
    {
        private static WmcMapInput active;
        private readonly MapGesture gesture = new MapGesture();
        private readonly List<uint> targets = new List<uint>(WingOrder.MaxUnits);
        private bool pressed, pressOnMap, canOrder;
        private GlobalPosition pressAt;
        private int selected;

        private string armedScope;

        public MapMode Mode { get; private set; }

        public bool Dragging { get; private set; }
        public float DragX { get; private set; }
        public float DragZ { get; private set; }
        public float DragRadius { get; private set; }

        private bool Armed => Mode != MapMode.Off;
        private bool Area => MapOrders.IsArea(Mode);

        public event Action<GlobalPosition> Placed;

        public WmcMapInput() => active = this;

        internal void ReleaseActive() { if (active == this) active = null; }

        public string Prompt(string scope) => MapOrders.Prompt(Mode, scope);

        public bool Arm(WmcContext c, MapMode mode)
        {
            if (mode == MapMode.Off)
            {
                Disarm();
                return true;
            }
            if (!DynamicMap.mapMaximized || SceneSingleton<DynamicMap>.i == null)
            {
                WingToast.Show("Open the map to place orders");
                return false;
            }
            if (c == null || !c.CanOrder)
            {
                WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready");
                return false;
            }
            if (OtherOwner() || !MapPicker.TryArm(MapPicker.WingPoint, MapPicker.GestureRight, MapOrders.Prompt(mode, c.ScopeLabel)))
            {
                WingToast.Show("Another map tool is armed - cancel it first");
                return false;
            }
            Mode = mode;
            armedScope = c.ScopeLabel;
            gesture.Clear();
            pressed = false;
            targets.Clear();
            Publish();
            return true;
        }

        public void Disarm()
        {
            Mode = MapMode.Off;
            Dragging = false;
            MapPicker.Disarm(MapPicker.WingPoint);
            gesture.Clear();
            pressed = false;
            targets.Clear();
            Publish();
        }

        private void Publish()
        {
            PauseKeyHold.Set(KeyHold.Map, Armed);
        }

        public static bool TakesRightClick
        {
            get
            {
                WmcMapInput m = active;
                return m != null && !m.Armed && m.selected > 0 && m.canOrder && DynamicMap.mapMaximized && !MapPicker.IsBusy &&
                    WmcPanel.Instance != null && WmcPanel.Instance.Visible;
            }
        }

        public void Update(WmcContext c, bool visible)
        {
            bool command = WmcPanel.Instance != null && WmcPanel.Instance.CommandShowing;
            selected = c != null && command ? c.Selection.Count : 0;
            canOrder = c != null && c.CanOrder;

            if (!visible || (Armed && !DynamicMap.mapMaximized))
            {
                if (Armed) Disarm();
                pressed = false;
                return;
            }
            if (Armed && BoscaliSummer.Core.Ui.MapTool.CancelPressed() && !WmcNameField.Typing)
            {
                Disarm();
                WingToast.Show("Map tool cancelled");
                return;
            }

            if (Armed && c != null && !string.Equals(armedScope, c.ScopeLabel, StringComparison.Ordinal))
            {
                armedScope = c.ScopeLabel;
                MapPicker.TryArm(MapPicker.WingPoint, MapPicker.GestureRight, MapOrders.Prompt(Mode, armedScope));
            }

            if (!MapOrders.Consumes(Armed, selected > 0 && canOrder, OtherOwner()))
            {
                pressed = false;
                Dragging = false;
                return;
            }
            Vector3 mouse = Input.mousePosition;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (Input.GetMouseButtonDown(1))
            {
                pressed = true;
                gesture.NotePointerDown(mouse.x, mouse.y);
                pressOnMap = WmcMapPointer.TryGet(map, out pressAt, out _, out _);
                return;
            }

            if (pressed && Area && pressOnMap && (Dragging || gesture.Moved(mouse.x, mouse.y))
                && WmcMapPointer.TryGet(map, out GlobalPosition now, out _, out _))
            {
                Dragging = true;
                DragX = pressAt.x;
                DragZ = pressAt.z;
                DragRadius = MapOrders.DragRadius(pressAt.x, pressAt.z, now.x, now.z);
            }
            if (!pressed || !Input.GetMouseButtonUp(1)) return;
            pressed = false;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Dragging)
            {
                Dragging = false;
                Place(c, pressAt, null, shift, DragRadius);
                return;
            }
            if (!gesture.ReleasedAsClick(mouse.x, mouse.y)) return;
            if (!WmcMapPointer.TryGet(map, out GlobalPosition point, out Unit unit, out _)) return;
            Place(c, point, unit, shift);
        }

        public void Place(WmcContext c, GlobalPosition point, Unit unit, bool shift, float radius = 0f)
        {
            MapPointer pointer = unit == null || unit.disabled ? MapPointer.Empty
                : DynamicMap.GetFactionMode(unit.NetworkHQ, false) == FactionMode.Enemy ? MapPointer.Enemy : MapPointer.Other;
            MapClick click = MapOrders.Resolve(Mode, selected > 0, pointer, shift);
            if (click == MapClick.None) return;
            if (shift && WmcQueue.TryKind(click, out PlanKind queued))
            {
                WmcQueue.Append(c, queued, point, radius);
                return;
            }
            if (click == MapClick.NeedEnemy)
            {
                WingToast.Show("Right-click an enemy on the map");
                return;
            }
            if (click == MapClick.AddPoint)
            {
                WingToast.Show(c.Draft.Add(point.x, point.z) ? "Point " + c.Draft.Count + " added" : "The route is full (16 points)");
                return;
            }
            WmcUi.Order(c, () =>
            {
                if (WingOrders.Run(Build(c, click, point, unit, radius)).Accepted) Placed?.Invoke(point);
            });
        }

        private WingOrder Build(WmcContext c, MapClick click, GlobalPosition point, Unit unit, float radius)
        {
            Waypoint at = Waypoint.At(point.x, point.z);
            switch (click)
            {
                case MapClick.Orbit: return WingOrder.Tasked(WingTask.Orbit(at), c.Scope);
                case MapClick.Hold:
                {
                    Vec3 from = From(c, out _);
                    return WingOrder.Tasked(WingTask.Hold(at, Vec3.HeadingDeg(new Vec3(point.x - from.X, 0f, point.z - from.Z))), c.Scope);
                }
                case MapClick.Cargo:
                    at.Action = ArrivalAction.Cargo;
                    return WingOrder.Tasked(WingTask.Move(at), c.Scope);
                case MapClick.Land:
                    at.Action = ArrivalAction.Land;
                    return WingOrder.Tasked(WingTask.Move(at), c.Scope);
                case MapClick.Cap: return WingOrder.Tasked(WingTask.Cap(at, radius > 0f ? radius : AreaGuard.CapRadius), c.Scope);
                case MapClick.Sweep: return WingOrder.Tasked(WingTask.Sweep(at, radius > 0f ? radius : AreaGuard.SweepRadius), c.Scope);
                case MapClick.Attack:
                case MapClick.AddTarget:
                {
                    if (click == MapClick.Attack) targets.Clear();
                    uint id = unit.persistentID.Id;
                    if (!targets.Contains(id) && targets.Count < WingOrder.MaxUnits) targets.Add(id);
                    return new WingOrder { Kind = OrderKind.Attack, Units = targets.ToArray(), Scope = c.Scope };
                }
                default: return WingOrder.Tasked(WingTask.Move(at), c.Scope);
            }
        }

        public static Vec3 From(WmcContext c, out float speed)
        {
            speed = 0f;
            WingService w = c?.Wing;
            if (w == null) return Vec3.Zero;
            WingPlanner p = w.PlannerOf(c.ScopeElement);
            if (p != null && p.Active && p.Lead != null)
            {
                speed = p.Lead.Speed;
                return p.Lead.Position;
            }
            Vec3 sum = Vec3.Zero;
            float v = 0f;
            int n = 0;
            foreach (WingMember m in w.Members)
            {
                if ((object)m.Aircraft == null || !m.Alive) continue;
                if (c.Selection.Count > 0 && !c.Selection.Contains(m.Aircraft.persistentID.Id)) continue;
                sum += m.Last.Pos;
                v += m.Last.Vel.Length;
                n++;
            }
            if (n > 0)
            {
                speed = v / n;
                return sum * (1f / n);
            }
            Aircraft player = w.Player;
            if (player == null) return Vec3.Zero;
            speed = player.rb != null ? player.rb.velocity.magnitude : 0f;
            return player.GlobalPosition().ToVec3();
        }

        private static bool OtherOwner() => MapPicker.IsBusy && !MapPicker.IsOwner(MapPicker.WingPoint);

        public static bool ConsumesNow()
        {
            WmcMapInput m = active;
            if (m == null || !DynamicMap.mapMaximized || WmcPanel.Instance == null || !WmcPanel.Instance.Visible) return false;
            if (!Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1) && !Input.GetMouseButtonUp(1)) return false;
            return MapOrders.Consumes(m.Armed, m.selected > 0 && m.canOrder, OtherOwner());
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    internal static class WmcMapControlsPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(DynamicMap __instance)
        {
            bool run = !WmcMapInput.ConsumesNow();
            if (run) WmcMap.Apply(__instance);
            return run;
        }
    }
}
