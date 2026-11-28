using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal struct AlexView
    {
        public uint Decoy, Host;
        public KiteState State;
        public byte Pips;
        public byte Captured;
        public byte Dragged;
        public KiteCut Reason;
        public float Line;
        public float Target;
        public float FreeLeft;
        public float Stamp;
    }

    internal static class AlexBoard
    {
        public static readonly Dictionary<uint, AlexView> Views = new Dictionary<uint, AlexView>();
        public static Action<AlexView> Changed;

        public static void Publish(AlexView view)
        {
            view.Stamp = Time.unscaledTime;
            Views[view.Decoy] = view;
            Changed?.Invoke(view);
        }

        public static void Remove(uint decoy)
        {
            if (!Views.TryGetValue(decoy, out AlexView view)) return;
            Views.Remove(decoy);
            view.State = KiteState.Gone;
            Changed?.Invoke(view);
        }

        public static bool TowedBy(uint host, out AlexView found)
        {
            foreach (AlexView view in Views.Values)
                if (view.Host == host && (view.State == KiteState.Deploy || view.State == KiteState.Towed))
                {
                    found = view;
                    return true;
                }
            found = default;
            return false;
        }

        public static bool FreeOf(uint host, out AlexView found)
        {
            found = default;
            bool any = false;
            foreach (AlexView view in Views.Values)
                if (view.Host == host && view.State == KiteState.Free && (!any || view.FreeLeft > found.FreeLeft))
                {
                    found = view;
                    any = true;
                }
            return any;
        }

        public static bool ForHost(uint host, out AlexView found) => TowedBy(host, out found) || FreeOf(host, out found);

        public static void Clear() => Views.Clear();
    }

    internal static class AlexDeflect
    {
        private static readonly AccessTools.FieldRef<Missile, GlobalPosition> AimPoint = AccessTools.FieldRefAccess<Missile, GlobalPosition>("aimPoint");
        private static readonly AccessTools.FieldRef<Missile, Vector3> TargetVel = AccessTools.FieldRefAccess<Missile, Vector3>("targetVel");
        private static readonly Dictionary<Missile, Missile> Pulled = new Dictionary<Missile, Missile>();

        public static void Pull(Missile threat, Missile decoy) => Pulled[threat] = decoy;

        public static void Release(Missile threat) => Pulled.Remove(threat);

        public static void Clear() => Pulled.Clear();

        public static void Apply(Missile threat)
        {
            if (Pulled.Count == 0 || threat == null || !Pulled.TryGetValue(threat, out Missile decoy)) return;
            if (decoy == null || decoy.disabled || threat.disabled)
            {
                Pulled.Remove(threat);
                return;
            }
            GlobalPosition aim = AimPoint(threat);
            threat.SetAimpoint(aim + AlexKite.DeflectShift(decoy.GlobalPosition() - aim), TargetVel(threat));
            VanguardStats.Bump("alex.deflected_ticks");
        }
    }

    internal static class AlexSuppress
    {
        private struct Hold
        {
            public int Decoys;
            public float At;
        }

        private static readonly Dictionary<Unit, Hold> Hosts = new Dictionary<Unit, Hold>();

        public static int Count => Hosts.Count;

        public static void Add(Unit host)
        {
            if (host == null) return;
            Hosts.TryGetValue(host, out Hold hold);
            if (hold.Decoys == 0) hold.At = -99f;
            hold.Decoys++;
            Hosts[host] = hold;
        }

        public static void Remove(Unit host)
        {
            if (ReferenceEquals(host, null) || !Hosts.TryGetValue(host, out Hold hold)) return;
            if (--hold.Decoys <= 0) Hosts.Remove(host);
            else Hosts[host] = hold;
        }

        public static bool Applies(Unit unit) => unit != null && Hosts.ContainsKey(unit);

        public static void Touch(Unit host)
        {
            Hold hold = Hosts[host];
            hold.At = Time.timeSinceLevelLoad;
            Hosts[host] = hold;
        }

        public static bool Recent(Unit host, float window) =>
            host != null && Hosts.TryGetValue(host, out Hold hold) && Time.timeSinceLevelLoad - hold.At <= window;

        public static void Clear() => Hosts.Clear();
    }
}
