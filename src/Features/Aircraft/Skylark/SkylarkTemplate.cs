using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkTemplate
    {
        internal const string Key = "BS_Skylark";
        internal const int PrefabHash = 0x42534B31;
        private const string ArtRoot = "assets/blueprinter/mods/boscalisummer/skylark/";
        internal const float EmptyMass = 3100f, FuelCapacity = 1000f, MaxThrust = 62000f;
        // Ducted fans pull hardest standing still: T/W about 2 in the hover (hovers near half power), fading to MaxThrust by 90 m/s.
        internal const float StaticGain = 1.35f;

        private const float ReferenceArm = 5.7611f;

        internal static float Scale { get; private set; } = 1f;
        internal static AircraftDefinition Definition { get; private set; }
        internal static string LastError { get; private set; }
        private static GameObject holder;
        private static AssetBundle bundle;
        private static bool building, failed;

        internal static string ArtBundle => bundle != null ? bundle.name : null;
        internal static Texture2D LoadTexture(string filename) => bundle.LoadAsset<Texture2D>(ArtRoot + "textures/" + filename);

        internal static Transform Node(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        private static readonly string[] Optional =
        {
            "GunTurret_Yaw", "GunTurret_Pitch", "GunBarrel", "GunMuzzle", "GunGlow", "GunBayDoor_R", "GunBayDoor_L",
            "GunCoil0", "GunCoil1", "GunCoil2", "GunCoil3", "GunCoil4", "GunCoil5", "Hardpoint_L3", "Hardpoint_R3", "Hardpoint_C", "Intake_Door_L", "Intake_Door_R",
            "Exhaust_Shutter_L", "Exhaust_Shutter_R", "C2_Mast", "Strobe_Top", "Strobe_Bottom"
        };

        internal static void Register(Encyclopedia encyclopedia, AssetBundle pack = null)
        {
            if (building || failed || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
            if (Encyclopedia.Lookup.ContainsKey(Key)) return;
            building = true;
            try
            {
                if (Definition == null)
                {
                    bundle = pack;
                    Definition = Build(encyclopedia);
                }
                if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
                ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(Definition);
                Encyclopedia.Lookup.Add(Key, Definition);
                encyclopedia.aircraftAndVehiclesCache = null;
                WeaponMount turret = SkylarkWeapons.TurretMount;
                if (!encyclopedia.weaponMounts.Contains(turret)) encyclopedia.weaponMounts.Add(turret);
                ((INetworkDefinition)turret).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(turret);
                Encyclopedia.WeaponLookup.Add(SkylarkWeapons.TurretKey, turret);
                Definition.mass = Definition.unitPrefab.GetComponentsInChildren<UnitPart>(true).Sum(p => p.mass);

                var manager = GameAccess.NetworkManagerOrNull;
                if (manager != null && manager.ClientObjectManager != null)
                    manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                Debug.Log("[Skylark] Registered " + Key + " native four-fan VTOL, empty mass " + Definition.mass + " kg, art scale " + Scale.ToString("0.000") + ", ground offset " + Definition.spawnOffset.y.ToString("0.000") + " m, " + Definition.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Length + " stations");
            }
            catch (Exception e)
            {
                failed = true;
                LastError = e.ToString();
                Debug.LogError("[Skylark] Registration failed: " + e);
            }
            finally { building = false; }
        }

        private static AircraftDefinition Build(Encyclopedia encyclopedia)
        {
            AircraftDefinition donor = encyclopedia.aircraft.First(d => d.jsonKey == "VTOLTrainer1");
            GameObject art = bundle.LoadAsset<GameObject>(ArtRoot + "bs_skylark.prefab");
            if (art == null) throw new InvalidOperationException("The Boscali Summer Blueprinter pack has no usable BS_Skylark prefab.");
            holder = new GameObject("SkylarkTemplates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
            go.name = Key;
            go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            go.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
            Aircraft aircraft = go.GetComponent<Aircraft>();
            AircraftDefinition definition = Object.Instantiate(donor);
            definition.name = Key;
            definition.jsonKey = Key;
            definition.code = "VS-4";
            definition.unitName = "VS-4 Skylark";
            definition.description = "A low-observable single-seat quad-fan VTOL scout and precision attacker. Four vectoring fans give it the tightest turn and quickest hover of any VTOL, and its faceted airframe is hard to see on radar. It trades payload, endurance and top speed for surprise and access to small landing sites.";
            definition.value = 26f;
            definition.radarSize = 0.03f;
            definition.manpower = 1;
            definition.spawnOffset = new Vector3(0, 1.03f, 0);
            definition.restRotation = Vector3.zero;
            definition.unitPrefab = go;

            definition.aircraftInfo = new AircraftInfo { emptyWeight = EmptyMass, maxWeight = 6300f, maxSpeed = 753f, stallSpeed = 150f, maneuverability = 7.5f };
            definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
            AircraftParameters p = definition.aircraftParameters;

            p.airfoils = donor.aircraftParameters.airfoils;

            p.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery
            {
                name = "Skylark tactical grey", faction = null,
                assetReference = donor.aircraftParameters.liveries[0].assetReference
            } };
            p.name = Key + "_Parameters";
            p.aircraftName = definition.unitName;
            p.rankRequired = 2;
            p.aircraftGLimit = 8f;
            p.maxSpeed = 205f;
            p.PIDReferenceAirspeed = 100f;
            p.takeoffSpeed = 30f;
            p.takeoffDistance = 35f;
            p.cornerSpeed = 95f;
            p.turningRadius = 350f;
            p.minimumRadarAlt = 35f;
            p.approachSpeed = 40f;
            p.landingSpeed = 45f;
            p.shortLandingSpeed = 20f;
            p.cruiseThrottle = 0.75f;
            p.DefaultFuelLevel = 0.7f;
            p.verticalLanding = true;
            ((Unit)aircraft).definition = definition;
            Transform model = Object.Instantiate(art, go.transform).transform;
            model.name = "SkylarkVisuals";
            model.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            model.localScale = Vector3.one;
            Dictionary<string, Transform> nodes = model.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
            Scale = (Vector3.Distance(nodes["Duct_FL"].position, nodes["Duct_RL"].position) + Vector3.Distance(nodes["Duct_FR"].position, nodes["Duct_RR"].position)) * .5f / ReferenceArm;
            definition.width = 7.3f * Scale;
            definition.height = 2.55f * Scale;
            definition.length = 10.116f * Scale;
            SkylarkWreckArt.Result wreck = RefitAirframe(aircraft, model, nodes);
            SkylarkStatusDisplay.Refit(aircraft, p, nodes);
            SkylarkMaterials.Refit(aircraft, nodes);
            RefitControls(aircraft, nodes);
            SkylarkAerodynamics.Configure(aircraft, nodes);
            RefitPropulsion(aircraft, nodes);
            definition.spawnOffset = new Vector3(0, RefitGear(aircraft, nodes) + .03f, 0);
            SkylarkLights.Refit(aircraft, nodes);
            RefitSensors(aircraft, nodes);
            SkylarkWeapons.Refit(aircraft, p, nodes, holder.transform, encyclopedia.weaponMounts);
            SkylarkCockpit.Refit(aircraft, nodes);
            go.AddComponent<SkylarkAnimation>().Configure(nodes);
            go.AddComponent<SkylarkDrive>().Configure(nodes);
            go.AddComponent<SkylarkFlightMode>();
            go.AddComponent<SkylarkMast>().Configure(nodes);
            if (nodes.ContainsKey("GunTurret_Yaw") && nodes.ContainsKey("GunTurret_Pitch")) go.AddComponent<SkylarkTurret>().Configure(nodes);
            SkylarkGeometry.WireDisintegration(aircraft);
            go.AddComponent<SkylarkDamage>().Configure(aircraft, nodes, wreck);
            go.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
            string[] absent = Optional.Where(n => !nodes.ContainsKey(n)).ToArray();
            if (absent.Length > 0) Debug.Log("[Skylark] art without optional nodes (those features stay off): " + string.Join(", ", absent));
            return definition;
        }

        private static SkylarkWreckArt.Result RefitAirframe(Aircraft aircraft, Transform model, Dictionary<string, Transform> nodes)
        {
            Transform root = aircraft.transform;
            AeroPart[] parts = root.GetComponentsInChildren<AeroPart>(true);
            Renderer[] nativeRenderers = root.GetComponentsInChildren<Renderer>(true).Where(r => !r.transform.IsChildOf(model)).ToArray();
            foreach (Renderer r in nativeRenderers) r.enabled = false;
            foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;

            var mapping = new Dictionary<string, string>
            {
                { "fuselage_R", "Fuselage_Engine" }, { "cockpit_R", "Intake_L" }, { "elevator_R", "Intake_R" },
                { "cockpit_F", "Fuselage_Cockpit" }, { "nose", "Fuselage_Nose" }, { "nozzle_main", "Fuselage_Radome" },
                { "intake_L", "Canard_L" }, { "intake_R", "Canard_R" },
                { "tail", "Fuselage_Tail" }, { "vstab1", "Fin_L" }, { "vstab2", "Fin_R" },
                { "rudder", "Ruddervator_L" }, { "elevator_L", "Ruddervator_R" },
                { "wingroot_FL", "LERX_L" }, { "wingroot_FR", "LERX_R" },
                { "wingroot_RL", "Sidepod_L" }, { "wingroot_RR", "Sidepod_R" },
                { "wing1_L", "Wing_L" }, { "wing1_R", "Wing_R" }, { "flap_L", "Flap_L" }, { "flap_R", "Flap_R" },
                { "wing2_L", "Arm_RL" }, { "wing2_R", "Arm_RR" }, { "aileron_L", "Elevon_L" }, { "aileron_R", "Elevon_R" },
                { "wingtip_L", "Endplate_L" }, { "wingtip_R", "Endplate_R" }
            };
            var partParents = new Dictionary<string, string>
            {
                { "cockpit_F", Key }, { "wingroot_FL", "cockpit_F" }, { "wingroot_FR", "cockpit_F" },
                { "nose", "cockpit_F" }, { "nozzle_main", "nose" }, { "intake_L", "nose" }, { "intake_R", "nose" },
                { "fuselage_R", Key }, { "wing2_L", "fuselage_R" }, { "wing2_R", "fuselage_R" },
                { "tail", "fuselage_R" }, { "vstab1", "tail" }, { "rudder", "vstab1" }, { "vstab2", "tail" }, { "elevator_L", "vstab2" },
                { "cockpit_R", Key }, { "elevator_R", Key },
                { "wingroot_RL", Key }, { "wingroot_RR", Key },
                { "wing1_L", Key }, { "flap_L", "wing1_L" }, { "aileron_L", "wing1_L" }, { "wingtip_L", "wing1_L" },
                { "wing1_R", Key }, { "flap_R", "wing1_R" }, { "aileron_R", "wing1_R" }, { "wingtip_R", "wing1_R" }
            };

            // Keep Internal_Radar bolted to Fuselage_Nose so blowing off Fuselage_Radome reveals the AESA dish.
            if (nodes.TryGetValue("Internal_Radar", out Transform radarNode) && nodes.TryGetValue("Fuselage_Nose", out Transform noseNode))
                radarNode.SetParent(noseNode, true);

            var byName = parts.ToDictionary(part => part.name);
            AeroPart rootPart = aircraft.GetComponent<AeroPart>();
            var originalPositions = parts.ToDictionary(part => part, part => part.transform.position);
            foreach (AeroPart part in parts)
            {
                if (part == rootPart) continue;
                AeroPart parentPart = partParents.TryGetValue(part.name, out string pName) && byName.TryGetValue(pName, out AeroPart found) ? found : rootPart;
                part.transform.SetParent(parentPart.transform, true);
            }

            // Place parents before children so world art positions stay exact across the rewired tree.
            var ordered = new List<AeroPart>(parts.Length);
            var queue = new Queue<AeroPart>();
            queue.Enqueue(rootPart);
            while (queue.Count > 0)
            {
                AeroPart current = queue.Dequeue();
                ordered.Add(current);
                foreach (AeroPart child in parts)
                    if (child != current && child.transform.parent == current.transform) queue.Enqueue(child);
            }
            foreach (AeroPart part in parts)
                if (!ordered.Contains(part)) ordered.Add(part);

            foreach (AeroPart part in ordered)
            {
                if (part == rootPart) continue;
                part.transform.SetPositionAndRotation(mapping.TryGetValue(part.name, out string name) ? nodes[name].position : originalPositions[part] * 0.65f, root.rotation);
            }

            AudioClip fallbackBreakSound = parts.SelectMany(p => p.Joints ?? Array.Empty<PartJoint>())
                .Select(j => j.breakSound).FirstOrDefault(c => c != null);
            GameObject[] fallbackDisFx = byName.TryGetValue("nose", out AeroPart donorNose) ? donorNose.disintegrationEffects : Array.Empty<GameObject>();
            if (byName.TryGetValue("nozzle_main", out AeroPart radomePart) && donorNose != null)
                radomePart.armorProperties = donorNose.armorProperties;
            if (byName.TryGetValue("elevator_R", out AeroPart rightIntake) && byName.TryGetValue("cockpit_R", out AeroPart leftIntake))
                rightIntake.armorProperties = leftIntake.armorProperties;

            foreach (AeroPart part in parts)
            {
                if (mapping.TryGetValue(part.name, out string name)) nodes[name].SetParent(part.transform, true);
                part.SetWingArea(part.WingArea * 0.32f * Scale * Scale);
                part.dragArea *= 0.55f * Scale * Scale;

                part.centerOfLift = Vector3.zero;
                part.centerOfMass = null;
                if (part.name == "elevator_R" || part.name == "nozzle_main") part.SetWingArea(0);

                if (part == rootPart)
                {
                    part.criticalPart = true;
                    continue;
                }
                part.criticalPart = part.name == "cockpit_F";
                ConfigurePartDamage(part, fallbackDisFx);
                AeroPart parentPart = partParents.TryGetValue(part.name, out string pName) && byName.TryGetValue(pName, out AeroPart found) ? found : rootPart;
                RewireJoint(part, parentPart, fallbackBreakSound);
            }
            float scale = EmptyMass / parts.Sum(part => part.mass);
            foreach (AeroPart part in parts) part.mass *= scale;

            void Reassign(string name, float mass, string recipient = Key)
            {
                AeroPart source = parts.First(p => p.name == name), target = parts.First(p => p.name == recipient);
                target.mass += source.mass - mass;
                source.mass = mass;
            }
            Reassign("cockpit_R", 50f); Reassign("elevator_R", 50f);
            Reassign("nozzle_main", 25f);
            Reassign("tail", 90f); Reassign("vstab1", 30f); Reassign("vstab2", 30f);
            Reassign("rudder", 25f); Reassign("elevator_L", 25f);
            Reassign("intake_L", 90f); Reassign("intake_R", 90f);
            Reassign("wing2_L", 90f); Reassign("wing2_R", 90f);
            foreach (FuelTank tank in root.GetComponentsInChildren<FuelTank>(true))
                if (tank.part != null && (tank.part.name == "nozzle_main" || tank.part.name == "cockpit_R" || tank.part.name == "elevator_R"))
                    Object.DestroyImmediate(tank);
            FuelTank[] tanks = root.GetComponentsInChildren<FuelTank>(true);
            float capacity = tanks.Sum(t => t.FuelCapacity);
            foreach (FuelTank tank in tanks) tank.fuelCapacity = tank.FuelCapacity * FuelCapacity / capacity;
            foreach (Transform node in nodes.Values)
                if (node.name.EndsWith("_LOD") || node.name.EndsWith("_Blur"))
                {
                    if (node.TryGetComponent<Renderer>(out var renderer)) renderer.enabled = false;
                }

            SkylarkAirframeMeshes.Apply(model, nodes);
            rootPart.centerOfMass = nodes["CenterOfMass"];
            SkylarkExterior.Refit(root, nodes);
            SkylarkDucts.Build(aircraft, nodes);
            SkylarkWreckArt.Result wreck = SkylarkWreckArt.Build(aircraft, nodes);
            SkylarkGeometry.Refit(aircraft, nodes);
            return wreck;
        }

        private static void ConfigurePartDamage(AeroPart part, GameObject[] fallbackDisFx)
        {
            if (part.disintegrationEffects == null || part.disintegrationEffects.Length == 0)
                part.disintegrationEffects = fallbackDisFx;
            if (part.name == "cockpit_F")
            {
                part.structuralThreshold = 0f;
                part.integrityThreshold = -40f;
                return;
            }
            bool primary = part.name == "fuselage_R" || part.name == "nose" || part.name == "tail"
                || part.name == "wing1_L" || part.name == "wing1_R"
                || part.name == "wingroot_RL" || part.name == "wingroot_RR"
                || part.name == "intake_L" || part.name == "intake_R"
                || part.name == "wing2_L" || part.name == "wing2_R";
            part.structuralThreshold = primary ? Mathf.Clamp(part.structuralThreshold, 15f, 25f) : Mathf.Clamp(part.structuralThreshold, 10f, 20f);
            if (part.integrityThreshold > -5f || part.integrityThreshold < -80f)
                part.integrityThreshold = primary ? -30f : -25f;
        }

        private static void RewireJoint(AeroPart part, AeroPart parentPart, AudioClip fallbackBreakSound)
        {
            PartJoint existing = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0] : null;
            Transform anchor = existing != null && existing.anchor != null ? existing.anchor : Empty(part.name + "_JointAnchor", part.transform, part.transform.position);
            anchor.position = part.transform.position;

            float minStrength = part.name == "cockpit_F" || part.name == "fuselage_R" || part.name == "nose" || part.name == "tail" ? 18000f
                : part.name == "wing1_L" || part.name == "wing1_R" || part.name == "wingroot_RL" || part.name == "wingroot_RR"
                || part.name == "intake_L" || part.name == "intake_R" || part.name == "wing2_L" || part.name == "wing2_R" ? 10000f
                : 5000f;
            float FiniteOr(float value, float floor) => float.IsNaN(value) || float.IsInfinity(value) || value <= 0f ? floor : Mathf.Max(floor, value);

            part.Joints = new[]
            {
                new PartJoint
                {
                    connectedPart = parentPart,
                    tensor = null,
                    solverIterations = 6,
                    breakForce = FiniteOr(existing != null ? existing.breakForce : 0f, minStrength),
                    breakTorque = FiniteOr(existing != null ? existing.breakTorque : 0f, minStrength),
                    anchor = anchor,
                    breakSound = existing != null && existing.breakSound != null ? existing.breakSound : fallbackBreakSound
                }
            };
        }

        internal static Bounds LocalBounds(Transform parent, IEnumerable<Renderer> renderers)
        {
            Bounds bounds = default;
            bool first = true;
            foreach (Renderer r in renderers)
            {
                Bounds b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 v = parent.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                    if (first) { bounds = new Bounds(v, Vector3.zero); first = false; } else bounds.Encapsulate(v);
                }
            }
            return bounds;
        }

        private static void RefitControls(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            foreach (ControlSurface surface in aircraft.GetComponentsInChildren<ControlSurface>(true))
            {
                string mesh = surface.name == "rudder" ? "Ruddervator_L" : surface.name == "elevator_L" ? "Ruddervator_R"
                    : surface.name == "aileron_L" ? "Elevon_L" : surface.name == "aileron_R" ? "Elevon_R" : null;
                if (mesh == null) { Object.DestroyImmediate(surface); continue; }
                Transform visual = nodes[mesh];
                AeroPart part = surface.attachedSurface as AeroPart;
                bool tail = mesh.StartsWith("Ruddervator");
                Transform motion;
                if (tail)
                {
                    motion = Empty(mesh + "_NativeHinge", part.transform, visual.position);
                    Vector3 axis = visual.TransformDirection(Vector3.forward);
                    Vector3 forward = Vector3.ProjectOnPlane(aircraft.transform.forward, axis).normalized;
                    if (Vector3.Cross(forward, axis).y < 0f) axis = -axis;
                    motion.rotation = Quaternion.LookRotation(forward, Vector3.Cross(forward, axis));
                    visual.SetParent(motion, true);
                    surface.pitchRange = -29f;
                    surface.yawRange = mesh.EndsWith("L") ? 26f : -26f;
                    surface.rollRange = 0f;
                    part.SetWingArea(.35f * Scale * Scale);
                }
                else
                {
                    motion = visual;

                    surface.rollRange = mesh.EndsWith("L") ? 26f : -26f;
                    surface.pitchRange = 14.5f;
                }
                Transform lift = Empty(mesh + "_Lift", motion, visual.position);
                lift.rotation = tail ? motion.rotation : Quaternion.identity;
                part.liftNormal = lift;
                surface.visibleMesh = motion.gameObject;
                surface.servoSpeed = 120f;
            }
            foreach (string side in new[] { "L", "R" })
            {
                AeroPart fin = nodes["Fin_" + side].GetComponentInParent<AeroPart>(true);
                Vector3 normal = nodes["Ruddervator_" + side].TransformDirection(Vector3.right);
                if (normal.y < 0f) normal = -normal;
                Transform lift = Empty("Fin_" + side + "_Lift", fin.transform, nodes["Fin_" + side].position);
                lift.rotation = Quaternion.LookRotation(aircraft.transform.forward, normal);
                fin.liftNormal = lift;
                fin.SetWingArea(.8f * Scale * Scale);
            }
            ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
            ControlsFilter.FlyByWire fbw = filter.flyByWire;
            fbw.gLimitPositive = 7.5f;
            fbw.cornerSpeed = 95f;
            fbw.maxRollSpeed = 210f;
            fbw.maxRollAngularVel = 7f;
            fbw.maxPitchAngularVel = 2.1f;
            fbw.yawTightness = 1.8f;
            ControlsFilter.AutoHover hover = filter.autoHover;
            hover.hoverBaseThrottle = .5f;
            hover.customAxis1Position = 0f;
            hover.customAxisSlowDown = 0f;

            aircraft.GetComponentInChildren<global::Autopilot>(true).hoverController.hoverThrottle = .76f;
        }

        private static void RefitPropulsion(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            foreach (ReactionControlSystem rcs in aircraft.GetComponentsInChildren<ReactionControlSystem>(true)) Object.DestroyImmediate(rcs);
            DuctedThrustSystem system = aircraft.GetComponent<DuctedThrustSystem>();
            JetNozzle donor = system.nozzles[0];
            JetNozzle[] oldNozzles = system.nozzles;
            foreach (JetNozzle old in oldNozzles) old.enabled = false;
            JetNozzle[] nozzles = new JetNozzle[4];
            var swivels = new DuctedThrustSystem.SwivelTransform[4];
            string[] suffixes = { "FL", "FR", "RL", "RR" };
            string[] owners = { "intake_L", "intake_R", "wing2_L", "wing2_R" };
            for (int i = 0; i < 4; i++)
            {
                AeroPart part = Node(aircraft.transform, owners[i]).GetComponent<AeroPart>();
                JetNozzle nozzle = Object.Instantiate(donor, part.transform);
                nozzle.name = "SkylarkNozzle_" + suffixes[i];
                nozzle.enabled = true;
                nozzle.transform.SetPositionAndRotation(nodes["Duct_" + suffixes[i]].position, Quaternion.identity);
                Transform thrust = new GameObject("SkylarkThrust_" + suffixes[i]).transform;
                thrust.SetParent(nozzle.transform, false);
                nozzle.part = part;
                nozzle.thrustTransform = thrust;
                nozzle.thrustProportion = i < 2 ? .2403f : .2597f;
                nozzle.pitchThrust = i < 2 ? -.16f : .16f;
                nozzle.rollThrust = i % 2 == 0 ? .16f : -.16f;
                nozzle.thrustMaxVolume = .42f;
                nozzle.vectorTransforms = Array.Empty<Transform>();
                nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
                nozzles[i] = nozzle;
                swivels[i] = new DuctedThrustSystem.SwivelTransform
                {
                    transform = thrust,
                    part = part,
                    // The game clamps the thrust swivel to [0, swivelDegrees]: 180 lets SkylarkFlightMode's fan brake point it past
                    // vertical toward reverse; the rate is a fraction of that span per second (270 deg/s as before).
                    swivelRate = 1.5f,
                    swivelDegrees = -180f,
                    swivelGain = 1f,
                    yawSwivel = i % 2 == 0 ? .22f : -.22f,
                };
            }
            system.nozzles = nozzles;
            foreach (JetNozzle old in oldNozzles) Object.DestroyImmediate(old);
            system.swivelTransforms = swivels;
            system.swivelLimit = 90f;
            system.minSpeedForForward = 45f;
            system.thrustAtAirspeed = new AnimationCurve(new Keyframe(0, StaticGain * MaxThrust), new Keyframe(90, MaxThrust), new Keyframe(180, .63f * MaxThrust), new Keyframe(230, .26f * MaxThrust));
            system.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
            AeroPart[] allParts = aircraft.GetComponentsInChildren<AeroPart>(true);
            AeroPart engineBody = allParts.FirstOrDefault(part => part.name == "fuselage_R");
            AeroPart intakeL = allParts.FirstOrDefault(part => part.name == "cockpit_R");
            AeroPart intakeR = allParts.FirstOrDefault(part => part.name == "elevator_R");
            var crit = new List<Turbofan.CriticalPart>();
            if (engineBody != null) crit.Add(new Turbofan.CriticalPart { part = engineBody, threshold = 80f, weight = 1f });
            if (intakeL != null) crit.Add(new Turbofan.CriticalPart { part = intakeL, threshold = 50f, weight = .25f });
            if (intakeR != null) crit.Add(new Turbofan.CriticalPart { part = intakeR, threshold = 50f, weight = .25f });
            foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
            {
                engine.nozzles = Array.Empty<JetNozzle>();
                engine.criticalParts = crit.ToArray();
                engine.staticThrust = MaxThrust;
                engine.fuelConsumptionMin = .10f;
                engine.fuelConsumptionMax = .65f;
                // Light to idle in ~1 s and idle to full in ~0.4 s (electric-assisted fans) instead of the donor jet's slow start and spool.
                engine.startupRate = Mathf.Max(engine.startupRate, engine.minRPM);
                engine.spoolRate = 2.5f * Mathf.Max(1100f, engine.maxRPM - engine.minRPM);
            }
        }

        internal static Transform Empty(string name, Transform parent, Vector3 position)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, Quaternion.identity);
            return t;
        }

        private static float RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            float lowest = 0f;
            float size = Scale / 1.15f;
            SkylarkGear.BuildWheelWells(aircraft, nodes, size);
            var built = new List<(LandingGear Gear, string Side, Transform Hinge, Transform Unsprung, Transform Axle, Transform Spin, Transform Mount, string[] DoorNames)>();
            LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
            foreach (LandingGear gear in gears)
            {
                bool front = gear.steering;
                string side = front ? "F" : gear.name.Contains("_L_") || gear.name.Contains("_L") ? "L" : "R";
                Transform visual = nodes["Gear_" + side];
                Transform wheel = nodes["Wheel_" + side];
                Transform mount = nodes.TryGetValue(front ? "LG_Front_Mount" : "LG_Main_Mount_" + side, out Transform m) ? m : null;
                AeroPart part = visual.GetComponentInParent<AeroPart>(true);
                Transform hinge = Empty("SkylarkGearHinge_" + side, part.transform, visual.position);
                visual.SetParent(hinge, true);
                gear.transform.SetParent(hinge, true);
                gear.transform.localRotation = Quaternion.identity;
                float radius = WheelRadius(aircraft.transform, wheel, (front ? .18f : .23f) * Scale), travel = .5f;
                lowest = Mathf.Min(lowest, aircraft.transform.InverseTransformPoint(wheel.position).y - radius);
                Transform stop = Empty("SkylarkBumpStop_" + side, hinge, wheel.position + Vector3.up * (travel - radius));
                Transform unsprung = Empty("SkylarkUnsprung_" + side, hinge, wheel.position);
                Transform axle = Empty("SkylarkAxle_" + side, unsprung, wheel.position);

                Transform spin = Empty("SkylarkWheelSpin_" + side, axle, wheel.position);
                wheel.SetParent(spin, true);
                BoxCollider collision = unsprung.gameObject.AddComponent<BoxCollider>();
                collision.size = new Vector3(.15f, radius * 2, radius * 2);
                collision.enabled = false;
                gear.attachedPart = part;
                gear.gearHinge = hinge;
                gear.bumpStop = stop.gameObject;
                gear.castPoint = stop;
                gear.unsprung = unsprung.gameObject;
                gear.axle = axle;
                gear.wheels = new[] { spin };
                gear.wheelRadius = radius;
                gear.suspensionTravel = travel;
                gear.springRate = front ? 150000f : 270000f;
                gear.dampingRate = front ? 14000f : 26000f;
                gear.maxCompression = travel * .78f;
                gear.gearCollider = collision;
                gear.foldDegrees = -90f;
                gear.foldSpeed = 45f;
                gear.hingeFoldMotion = Vector3.zero;
                gear.strutRotationTransform = axle;
                gear.strutRotation = 0f;
                gear.extendedDrag = .12f;
                gear.joints = Array.Empty<LandingGear.IKJoint>();
                gear.movingParts = Array.Empty<GearPart>();
                string[] doorNames = front ? new[] { "GearDoor_F_L", "GearDoor_F_R" }
                    : new[] { "GearDoor_" + side, "GearDoor_Inboard_" + side };
                var doors = new List<LandingGear.GearDoor>();
                for (int i = 0; i < doorNames.Length; i++)
                {
                    float open = (side == "R" || front && i == 1 ? 1f : -1f) * (front ? 75f : 80f);
                    if (!front && i == 1) open = -open;
                    doors.Add(new LandingGear.GearDoor { transform = nodes[doorNames[i]], closedAngle = Vector3.zero, openAngle = new Vector3(0, open, 0) });
                }
                gear.gearDoors = doors;
                gear.dust.transform.position = wheel.position;
                built.Add((gear, side, hinge, unsprung, axle, spin, mount, doorNames));
            }
            SkylarkGear.Install(aircraft, nodes).ConfigureLegs(aircraft, nodes, built, size);
            return -lowest;
        }

        private static float WheelRadius(Transform root, Transform wheel, float fallback)
        {
            Renderer[] tyres = wheel.GetComponentsInChildren<Renderer>(true);
            if (tyres.Length == 0) return fallback;
            Vector3 extents = LocalBounds(root, tyres).extents;
            float radius = (extents.y + extents.z) * .5f;
            return radius > .1f && radius < .6f ? radius : fallback;
        }

        private static void RefitSensors(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            UnitPart nose = nodes["Fuselage_Nose"].GetComponentInParent<UnitPart>(true);
            foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
            {
                UnitPart owner = detector is Radar ? nose : nodes["Fuselage_Cockpit"].GetComponentInParent<UnitPart>(true);
                Transform mount = Empty(detector is Radar ? "SkylarkRadar" : "SkylarkPilotVision", owner.transform,
                    detector is Radar ? nodes["Fuselage_Radome"].position : nodes["CamPoint"].position);
                detector.scanner = mount;
                detector.part = owner;

                detector.rotators = Array.Empty<TargetDetector.Rotator>();
            }
            TargetCam camera = aircraft.targetCam;
            camera.attachedPart = nose;
            camera.camMountForward = Empty("SkylarkCameraForward", nose.transform, nodes["Scanner"].position);
            Transform rear = Empty("SkylarkCameraRear", nodes["RearCam"].GetComponentInParent<UnitPart>(true).transform, nodes["RearCam"].position);
            rear.localRotation = Quaternion.Euler(0, 180f, 0);
            camera.camMountRear = rear;
            Transform landing = Empty("SkylarkCameraLanding", aircraft.transform, nodes["LandingCam"].position);
            landing.localRotation = Quaternion.Euler(90f, 0, 0);
            camera.camMountLanding = landing;
            camera.targetScreenRenderer = nodes["Tacscreen"].GetComponent<Renderer>();
            camera.vtolLandingCam = true;
            foreach (FlareEjector flare in aircraft.GetComponentsInChildren<FlareEjector>(true))
            {
                flare.ejectionPoints = new[] { "L", "R" }.Select(s => new FlareEjector.EjectionPoint
                { part = nodes["FlareEjector_" + s].GetComponentInParent<UnitPart>(true), transform = nodes["FlareEjector_" + s] }).ToArray();
                flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            }
            foreach (ChaffEjector chaff in aircraft.GetComponentsInChildren<ChaffEjector>(true))
            {
                chaff.ejectionPoints = new[] { "L", "R" }.Select(s => new ChaffEjector.EjectionPoint
                { part = nodes["FlareEjector_" + s].GetComponentInParent<UnitPart>(true), transform = nodes["FlareEjector_" + s] }).ToArray();
                chaff.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
            }
        }
    }
}
