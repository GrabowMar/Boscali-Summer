using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneWingBay : MonoBehaviour
    {
        internal const string HardpointPrefix = "Hardpoint_WingBay_";
        internal const float DoorHold = 4f;
        private const float RailDelay = 1.15f, RailLength = 6.4f, RailSpeed = 9f;
        [SerializeField] private Transform[] points;
        private Aircraft aircraft;
        private WeaponManager manager;

        internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            var points = new List<Transform>(6);
            foreach (var node in nodes.Where(n => n.Key.StartsWith(HardpointPrefix, StringComparison.Ordinal))
                                      .OrderBy(n => n.Key, StringComparer.Ordinal))
            {
                string key = node.Key.Substring(HardpointPrefix.Length);
                Transform cell = node.Value.parent;
                Transform port = nodes["WingBayDoor_Port_" + key], starboard = nodes["WingBayDoor_Starboard_" + key];
                MeshRenderer indicator = nodes["WingBayIndicator_" + key].GetComponent<MeshRenderer>();
                var lamp = new GameObject("WingBayServiceLamp").transform;
                lamp.SetParent(cell, false);
                lamp.localPosition = new Vector3(0f, -.3f, 3.4f);
                lamp.localRotation = Quaternion.Euler(60f, 180f, 0f);
                Light service = lamp.gameObject.AddComponent<Light>();
                service.type = LightType.Spot;
                service.color = new Color(1f, .87f, .70f);
                service.intensity = 5f;
                service.range = 10f;
                service.spotAngle = 115f;
                service.shadows = LightShadows.None;
                service.enabled = false;
                cell.gameObject.AddComponent<MegaplaneWingCell>().Bind(port, starboard, service, indicator);
                points.Add(node.Value);
            }
            aircraft.gameObject.AddComponent<MegaplaneWingBay>().points = points.ToArray();
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            manager = aircraft.weaponManager;
            manager.OnWeaponsLoaded += SetDropRails;
        }

        private void OnDestroy()
        {
            if (manager != null) manager.OnWeaponsLoaded -= SetDropRails;
        }

        private void SetDropRails()
        {
            var byRail = new HashSet<Weapon>();
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i] == null) continue;
                foreach (MountedMissile round in points[i].GetComponentsInChildren<MountedMissile>(true))
                {
                    round.railDirection = MountedMissile.RailDirection.Down;
                    round.railDelay = RailDelay;
                    round.railLength = RailLength;
                    round.railSpeed = RailSpeed;

                    round.bayDoors = Array.Empty<BayDoor>();
                    round.priority = i;
                    byRail.Add(round);
                }
            }
            foreach (WeaponStation station in aircraft.weaponStations)
                if (station.Weapons.Any(byRail.Contains)) station.SortWeapons(aircraft);
        }

    }

    internal sealed class MegaplaneWingCell : BayDoor
    {
        [SerializeField] private Transform port, starboard;
        [SerializeField] private Light service;
        [SerializeField] private MeshRenderer lens;
        private MaterialPropertyBlock illuminated;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        internal float Open => openAmount;

        internal void Bind(Transform leftDoor, Transform rightDoor, Light lamp, MeshRenderer indicator)
        {
            port = leftDoor;
            starboard = rightDoor;
            service = lamp;
            lens = indicator;
            openSpeed = 1.2f;
            closeSpeed = .72f;
        }

        public override void OpenDoor(float duration) => base.OpenDoor(Mathf.Max(openTimer, duration));

        public override void Update()
        {
            base.Update();
            float angle = Mathf.SmoothStep(0f, 104f, openAmount);
            port.localRotation = Quaternion.AngleAxis(-angle, Vector3.forward);
            starboard.localRotation = Quaternion.AngleAxis(angle, Vector3.forward);
            bool warning = openAmount > .25f;
            if (service.enabled == warning) return;
            service.enabled = warning;
            if (illuminated == null)
            {
                illuminated = new MaterialPropertyBlock();
                illuminated.SetColor(Emission, new Color(3.1f, 1.1f, .14f));
            }
            lens.SetPropertyBlock(warning ? illuminated : null);
        }
    }
}
