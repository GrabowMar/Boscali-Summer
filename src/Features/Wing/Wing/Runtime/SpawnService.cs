using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal struct LaunchRequest
    {
        public Airbase Field;
        public AircraftDefinition Type;
        public int Count;

        public WingPilot Pilot;

        public string Template;
        public bool OwnLoadout;

        public float Fuel;

        public float Price;
        public bool Sandbox;
    }

    internal struct InboundRow
    {
        public AircraftDefinition Type;
        public WingPilot Pilot;
        public Airbase Field;
        public InboundPhase Phase;

        public float Eta;
    }

    internal sealed class SpawnService : IWingService
    {
        public static float MinLeaderAgl = 300f;

        public static SpawnService Instance { get; private set; }

        public string Name => "Spawn";
        public int Pending => pending.Count;

        public int PendingTotal => pending.Count + groundPending.Count;


        public int Unspawned
        {
            get
            {
                int n = 0;
                foreach (GroundLaunch g in groundPending)
                    if ((object)g.Aircraft == null) n++;
                return n;
            }
        }

        public bool IsPending(Aircraft a)
        {
            if (pending.Contains(a)) return true;
            foreach (GroundLaunch g in groundPending)
                if (ReferenceEquals(g.Aircraft, a)) return true;
            return false;
        }

        private readonly List<Aircraft> pending = new List<Aircraft>();
        private readonly HashSet<Aircraft> settling = new HashSet<Aircraft>();
        private readonly Dictionary<Aircraft, float> pendingSince = new Dictionary<Aircraft, float>();
        public static float AdoptTimeoutSeconds = 10f, FallbackRotaryCruise = 60f;

        public static float HangarSpawnTimeoutSeconds = 30f;

        private sealed class GroundLaunch
        {
            public Hangar Hangar;
            public GameObject Before;
            public Aircraft Aircraft;
            public FieldTraffic Traffic;
            public WingPose Spawn;
            public int HangarIndex = -1, StartNode = -1;
            public Vec3[] TaxiPrefix;
            public WingLedger.Charge Charge;
            public float Since;
            public bool Settling;
            public bool DelayedHangar;

            public WingPilot Pilot;
            public Airbase Field;

            public bool Air;
        }

        private struct Joining
        {
            public int MemberId;
            public AircraftDefinition Type;
            public Airbase Field;
        }

        private readonly List<GroundLaunch> groundPending = new List<GroundLaunch>();
        private readonly List<Joining> joining = new List<Joining>();

        public SpawnService() => Instance = this;

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public void Activate() => Clear();

        public void Deactivate() => Clear();

        public void Tick(float dt) { }

        public void FixedTick(float dt)
        {
            StepGroundLaunches();
            PruneJoining();
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Aircraft a = pending[i];
                if (a == null || a.disabled)
                {
                    pending.RemoveAt(i);
                    settling.Remove(a);
                    pendingSince.Remove(a);
                    continue;
                }
                Pilot p = AircraftReadout.PrimaryPilot(a);
                if (p == null || p.currentState == null)
                {
                    if (pendingSince.TryGetValue(a, out float since) && Time.time - since > AdoptTimeoutSeconds)
                    {
                        WingLog.Logger.LogWarning($"[Spawn] {a.definition.unitName} never initialised its AI; not adopted");
                        pending.RemoveAt(i);
                        settling.Remove(a);
                        pendingSince.Remove(a);
                    }
                    continue;
                }
                if (settling.Add(a)) continue;
                settling.Remove(a);
                pending.RemoveAt(i);
                pendingSince.Remove(a);
                if (WingService.Instance == null || !WingService.Instance.Adopt(a))
                    WingLog.Logger.LogWarning($"[Spawn] {a.definition.unitName} could not join the wing and keeps the game's AI");
            }
        }

        private static AircraftDefinition DefaultEscort()
        {
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (encyclopedia == null) return null;
            foreach (AircraftDefinition d in encyclopedia.aircraft)
            {
                Aircraft a = d != null && d.unitPrefab != null && d.jsonKey != "UFO" ? d.unitPrefab.GetComponent<Aircraft>() : null;
                Pilot pilot = a != null && a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
                if (pilot != null && pilot.pilotType != Pilot.PilotType.VTOL && pilot.pilotType != Pilot.PilotType.Helo) return d;
            }
            return null;
        }

        public int Call(int n, AircraftDefinition definition)
        {
            WingService wing = WingService.Instance;

            Aircraft player = wing?.Player;
            Aircraft leader = wing?.Leader;
            if (leader == null) leader = player;

            Aircraft caller = player != null ? player : leader;
            if (wing?.Selection == null || leader == null)
            {
                WingToast.Show("Not flying");
                return 0;
            }
            if (!leader.IsServer)
            {
                WingToast.Show("Only the host can call wingmen");
                return 0;
            }

            bool hovers = ProfileReader.IsVtol(caller) || caller.GetComponent<DuctedThrustSystem>() != null;
            float minAgl = hovers ? 30f : MinLeaderAgl;
            if (caller.radarAlt < minAgl)
            {
                WingToast.Show($"Climb above {minAgl:0} m first");
                return 0;
            }
            if (definition == null && hovers)
            {
                definition = DefaultEscort();
                if (definition != null) WingToast.Show("Escort: " + definition.unitName);
            }
            if (definition == null) definition = caller.definition;
            GameObject prefab = definition != null ? definition.unitPrefab : null;
            Aircraft template = prefab != null ? prefab.GetComponent<Aircraft>() : null;
            if (template == null || template.pilots == null || template.pilots.Length == 0 || template.pilots[0] == null ||
                template.pilots[0].pilotType == Pilot.PilotType.VTOL)
            {
                WingToast.Show("VTOL aircraft cannot fly formation");
                return 0;
            }
            bool rotary = template.pilots[0].pilotType == Pilot.PilotType.Helo;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null)
            {
                WingToast.Show("Spawner unavailable");
                return 0;
            }

            int room = WingService.MaxMembers - wing.Members.Count - pending.Count - groundPending.Count;
            n = Math.Min(n, room);
            if (n <= 0)
            {
                WingToast.Show("Wing is full");
                return 0;
            }

            Vec3 lp = leader.GlobalPosition().ToVec3();
            Vec3 lv = leader.CockpitRB().velocity.ToVec3();
            Vec3 v0 = rotary ? AirStart.RotaryVelocity(lv, RotaryCruise(template)) : AirStart.Velocity(lv, LoadedMinimum(definition, template));
            Quaternion rotation = Quaternion.LookRotation((rotary ? AirStart.Heading(lv) : AirStart.Direction(v0)).ToUnity());
            LiveryKey livery = definition == leader.definition ? leader.NetworkLiveryKey : default;
            int spawned = 0;
            for (int k = 0; k < n; k++)
            {
                int slot = wing.Members.Count + pending.Count;
                float right = SlotSolver.SlotFor(wing.Selection.Current, slot).Right;
                Vec3 probe = rotary ? AirStart.RotaryPosition(lp, lv, right, slot, 0f) : AirStart.ForSlot(wing.Selection.Current, slot, lp, lv, 0f);
                float ground = TerrainProbe.GroundY(probe);
                Vec3 pos = rotary ? AirStart.RotaryPosition(lp, lv, right, slot, ground) : AirStart.ForSlot(wing.Selection.Current, slot, lp, lv, ground);
                try
                {
                    Aircraft a = spawner.SpawnAircraft(null, prefab, null, 1f, livery, pos.ToGlobal(), rotation, v0.ToUnity(),
                        null, leader.NetworkHQ, "WingCommand_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        leader.skill, leader.bravery);
                    if (a == null) break;
                    pending.Add(a);
                    pendingSince[a] = Time.time;
                    spawned++;
                }
                catch (Exception e)
                {
                    WingLog.Logger.LogError("[Spawn] air-start failed: " + e);
                    break;
                }
            }
            WingToast.Show(spawned > 0 ? $"{spawned} × {definition.unitName} inbound" : "Air-start failed; see the log");
            return spawned;
        }

        private static float RotaryCruise(Aircraft template)
        {
            float maxSpeed = 0f;
            try
            {
                AircraftParameters p = template.GetAircraftParameters();
                if (p != null) maxSpeed = p.maxSpeed;
            }
            catch (Exception e)
            {
                WingLog.Verbose("[Spawn] helicopter parameters unreadable on the prefab: " + e.Message);
            }

            return maxSpeed > 0f
                ? AirframeProfile.Derive(new ProfileInputs { Class = AirframeClass.Rotary, MaxSpeed = maxSpeed }).CruiseSpeed
                : FallbackRotaryCruise;
        }

        private static float LoadedMinimum(AircraftDefinition definition, Aircraft template)
        {
            AircraftParameters ap = template.GetAircraftParameters();
            return AirframeProfile.Derive(new ProfileInputs
            {
                PublishedStallKmh = definition.aircraftInfo != null ? definition.aircraftInfo.stallSpeed : 0f,
                LandingSpeed = ap != null ? ap.landingSpeed : 0f,
                TakeoffSpeed = ap != null ? ap.takeoffSpeed : 0f,
            }).MinimumSpeed(1f);
        }

        public int LaunchFromField(Airbase airbase, AircraftDefinition definition, int n, bool sandbox = false)
        {
            int launched = LaunchFromField(new LaunchRequest { Field = airbase, Type = definition, Count = n, Price = -1f, Sandbox = sandbox },
                out string answer, out _, out _);
            WingToast.Show(answer);
            return launched;
        }

        public int LaunchFromField(in LaunchRequest r, out string answer, out string refusal, out string seated)
        {
            refusal = seated = null;
            bool sandbox = r.Sandbox || WingSettings.Instance.SandboxFreeCalls.Value;
            AircraftDefinition definition = r.Type;
            Airbase airbase = r.Field;
            WingService wing = WingService.Instance;

            Aircraft player = wing?.Player != null ? wing.Player : wing?.Leader;
            if (wing?.Selection == null || airbase == null || definition == null || player == null)
            {
                answer = "No field to launch from";
                return 0;
            }
            if (!player.IsServer)
            {
                answer = "Only the host can call wingmen";
                return 0;
            }
            string field = BaseName.Of(airbase.SavedAirbase != null ? airbase.SavedAirbase.DisplayName : null,
                airbase.SavedAirbase != null ? airbase.SavedAirbase.UniqueName : null, airbase.name);
            FactionHQ hq = airbase.CurrentHQ != null ? airbase.CurrentHQ : player.NetworkHQ;
            if (airbase.CurrentHQ != null && airbase.CurrentHQ != player.NetworkHQ)
            {
                answer = field + " is not a friendly field";
                return 0;
            }
            GameObject prefab = definition.unitPrefab;
            Aircraft template = prefab != null ? prefab.GetComponent<Aircraft>() : null;
            if (template == null || template.pilots == null || template.pilots.Length == 0 || template.pilots[0] == null ||
                template.pilots[0].pilotType == Pilot.PilotType.VTOL)
            {
                answer = "VTOL aircraft cannot fly formation";
                return 0;
            }

            bool airStart = airbase.AttachedAirbase && ProfileReader.ClassOf(template) == AirframeClass.FixedWing;
            FieldTraffic traffic = airStart ? null : FieldRegistry.For(airbase);
            if (traffic == null && !airStart)
            {
                answer = field + " has no runway to take off from";
                return 0;
            }
            int n = Math.Min(r.Count, WingService.MaxMembers - wing.Members.Count - pending.Count - groundPending.Count);
            if (n <= 0)
            {
                answer = "Wing is full";
                return 0;
            }
            float fuel = r.Fuel > 0f ? Math.Min(r.Fuel, 1f) : 1f;
            var used = new HashSet<Hangar>();
            int launched = 0;
            string refused = null, firstPilot = null;
            for (int k = 0; k < n; k++)
            {
                WingPilot pilot = null;
                try
                {
                    CallQuote quote = WingLedger.Quote(definition, hq, !airStart, sandbox, r.Price);
                    if (!quote.Allowed)
                    {
                        refused = quote.Reason;
                        break;
                    }
                    if (k == 0 && r.Pilot != null)
                    {
                        if (!WingPilotRoster.IsFree(r.Pilot))
                        {
                            refused = r.Pilot.Callsign + " is not free";
                            break;
                        }
                        WingPilotRoster.Select(r.Pilot);
                    }
                    pilot = WingPilotRoster.ReserveForRequisition();

                    Loadout loadout = WingLoadoutCatalog.Build(definition, r.Template ?? (r.OwnLoadout ? CallSpec.YourLoadout : null));

                    LiveryKey livery = WingLoadoutTemplates.LiveryFor(definition, hq);

                    if (loadout != null) WingLoadoutCatalog.Vet(loadout, definition, airbase, hq);

                    GroundLaunch launch = airStart
                        ? FromAirStart(airbase, definition, template, hq, player, loadout, fuel, livery,
                            wing.Members.Count + pending.Count + groundPending.Count)
                        : airbase.CurrentHQ != null ? FromHangar(airbase, definition, traffic, used, loadout, fuel, livery) : null;
                    if (launch == null && !airStart)
                    {
                        quote = WingLedger.Quote(definition, hq, false, sandbox, r.Price);
                        if (!quote.Allowed)
                        {
                            refused = quote.Reason;
                            WingPilotRoster.ReleaseReservation(pilot, restoreSelection: true);
                            break;
                        }
                        launch = FromServicePoint(airbase, definition, traffic, hq, player, loadout, fuel, livery,
                            ProfileReader.ClassOf(template) == AirframeClass.FixedWing);
                    }
                    if (launch == null)
                    {
                        WingPilotRoster.ReleaseReservation(pilot, restoreSelection: true);
                        break;
                    }
                    bool viaHangar = launch.Hangar != null;

                    if (viaHangar && sandbox && hq != null) hq.ModifyUnitSupply(definition, 1);
                    launch.Charge = WingLedger.Take(quote, hq, definition, viaHangar, sandbox);
                    launch.Pilot = pilot;
                    launch.Field = airbase;
                    launch.Since = Time.time;
                    groundPending.Add(launch);
                    WingLedger.MarkSandbox(launch.Aircraft, launch.Charge);
                    if (sandbox && launch.DelayedHangar && ReferenceEquals(launch.Aircraft, null))
                        SandboxAirframe.MarkNext(launch.Hangar, launch.Before, hq, definition);
                    if (launched++ == 0) firstPilot = pilot != null ? pilot.Callsign : null;
                }
                catch (Exception e)
                {
                    WingPilotRoster.ReleaseReservation(pilot, restoreSelection: true);
                    WingLog.Logger.LogError("[Spawn] field launch failed: " + e);
                    break;
                }
            }
            answer = launched > 0 ? CallWords.Launched(launched, definition.unitName, field, firstPilot, refused)
                : CallWords.Refused(definition.unitName, refused, field);
            refusal = refused;
            seated = firstPilot;
            return launched;
        }

        public int Inbound(InboundRow[] into)
        {
            int n = 0, total = 0;
            foreach (GroundLaunch g in groundPending)
            {
                if (n < into.Length)
                    into[n++] = new InboundRow
                    {
                        Type = g.Charge.Definition, Pilot = g.Pilot, Field = g.Field, Eta = float.NaN,
                        Phase = InboundRules.Phase((object)g.Aircraft != null, false, true, GroundPhase.Parked),
                    };
                total++;
            }
            foreach (Aircraft a in pending)
            {
                if (n < into.Length && a != null)
                    into[n++] = new InboundRow { Type = a.definition, Phase = InboundPhase.Spawning, Eta = float.NaN };
                total++;
            }
            WingService wing = WingService.Instance;
            foreach (Joining j in joining)
            {
                WingMember m = MemberById(wing, j.MemberId);
                if (m == null) continue;
                InboundPhase phase = InboundRules.Phase(true, true, m.OnGround, m.Ground != null ? m.Ground.Phase : GroundPhase.Done);
                if (n < into.Length)
                    into[n++] = new InboundRow
                    {
                        Type = j.Type, Pilot = WingPilotRoster.Of(m.Aircraft), Field = j.Field, Phase = phase,
                        Eta = InboundRules.Eta(phase, m.Brain.LastRejoin.InterceptSeconds),
                    };
                total++;
            }
            return total;
        }

        private static WingMember MemberById(WingService wing, int id)
        {
            if (wing == null) return null;
            foreach (WingMember m in wing.Members)
                if (m.Id == id) return m;
            return null;
        }

        private void PruneJoining()
        {
            WingService wing = WingService.Instance;
            for (int i = joining.Count - 1; i >= 0; i--)
            {
                WingMember m = MemberById(wing, joining[i].MemberId);
                if (m == null || !InboundRules.StillInbound(m.Alive, m.Released, m.Recovery != null, m.Engaged, m.OnGround,
                        m.Ground != null ? m.Ground.Phase : GroundPhase.Done, m.Brain.Mind.Current))
                    joining.RemoveAt(i);
            }
        }

        private static void Drop(GroundLaunch g)
        {
            try
            {
                if (ReferenceEquals(g.Aircraft, null))
                    g.Aircraft = HangarCancellation.Delivery(g.Hangar, g.Before);
                bool waiting = g.DelayedHangar && g.Hangar != null && !g.Hangar.Available;
                WingLedger.Refund(g.Charge, g.Aircraft, waiting);
                if (g.Charge.Cancellation.WaitingForHangar)
                    HangarCancellation.Watch(g.Hangar, g.Before, g.Charge);
            }
            finally { WingPilotRoster.ReleaseReservation(g.Pilot, restoreSelection: true); }
        }

        private static GroundLaunch FromHangar(Airbase airbase, AircraftDefinition definition, FieldTraffic traffic, HashSet<Hangar> used,
            Loadout loadout, float fuel, LiveryKey livery)
        {
            if (airbase.hangars == null) return null;
            for (int i = 0; i < airbase.hangars.Count; i++)
            {
                Hangar h = airbase.hangars[i];
                if (h == null || used.Contains(h) || h.Disabled || !h.Available || !h.CanSpawnAircraft(definition)) continue;

                int sample = FieldBounds.SampleOf(traffic.Field, i);
                if (sample < 0) continue;
                GameObject before = h.spawnedObject;
                var accepted = h.TrySpawnAircraft(null, definition, livery, loadout, fuel);
                if (!accepted.Allowed) continue;
                used.Add(h);
                Transform t = h.GetSpawnTransform();
                return new GroundLaunch
                {
                    Hangar = h, Before = before, DelayedHangar = accepted.DelayedSpawn,
                    Aircraft = HangarCancellation.Delivery(h, before), Traffic = traffic, HangarIndex = sample,
                    Spawn = new WingPose(t.GlobalPosition().ToVec3(), t.forward.ToVec3()),
                };
            }
            return null;
        }

        private GroundLaunch FromServicePoint(Airbase airbase, AircraftDefinition definition, FieldTraffic traffic, FactionHQ hq, Aircraft player,
            Loadout loadout, float fuel, LiveryKey livery, bool taxiRequired)
        {
            if (!ServiceSpots.Pick(traffic, SpotTaken(traffic), out ServiceSpot spot, taxiRequired)) return null;
            Vec3 at = spot.WingPose.Pos;

            Vector3 local = at.ToLocal();
            RaycastHit[] hits = Physics.RaycastAll(local + Vector3.up * SafeRelocate.SurfaceProbeHeight, Vector3.down,
                                                   2f * SafeRelocate.SurfaceProbeHeight);
            float[] ys = new float[hits.Length];
            int n = 0;
            foreach (RaycastHit hit in hits)
                if (hit.collider != null) ys[n++] = hit.point.GlobalY();
            float surfaceY = SurfacePick.Closest(at.Y, ys, n, SafeRelocate.SurfaceProbeHeight);
            Vec3 pos = new Vec3(at.X, surfaceY + definition.spawnOffset.y, at.Z);
            Quaternion rotation = Quaternion.LookRotation(spot.WingPose.Fwd.Horizontal.Normalized.ToUnity()) * Quaternion.Euler(definition.restRotation);
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null) return null;
            Aircraft a = spawner.SpawnAircraft(null, definition.unitPrefab, loadout, fuel, livery, pos.ToGlobal(),
                rotation, Vector3.zero, null, hq, "WingCommand_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                player.skill, player.bravery);
            if (a == null) return null;

            if (loadout == null && a.weaponManager != null) a.Networkloadout = a.weaponManager.SelectAIAircraftWeapons(airbase);
            return new GroundLaunch { Aircraft = a, Traffic = traffic, Spawn = spot.WingPose, StartNode = spot.StartNode, TaxiPrefix = spot.TaxiPrefix };
        }

        private static GroundLaunch FromAirStart(Airbase carrier, AircraftDefinition definition, Aircraft template, FactionHQ hq, Aircraft player,
            Loadout loadout, float fuel, LiveryKey livery, int slot)
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            WingService wing = WingService.Instance;
            if (spawner == null || wing?.Selection == null) return null;
            Transform t = carrier.transform;
            Rigidbody rb = carrier.GetComponentInParent<Rigidbody>();
            Vec3 bow = t.forward.ToVec3().Horizontal;

            Vec3 track = (bow.SqrLength > 1e-4f ? bow.Normalized : Vec3.Forward) * Math.Max(rb != null ? rb.velocity.magnitude : 0f, 2f);
            Vec3 at = t.GlobalPosition().ToVec3();
            Vec3 v0 = AirStart.Velocity(track, LoadedMinimum(definition, template));
            Vec3 probe = AirStart.ForSlot(wing.Selection.Current, slot, at, track, 0f);
            Vec3 pos = AirStart.ForSlot(wing.Selection.Current, slot, at, track, TerrainProbe.GroundY(probe));
            Vec3 fwd = AirStart.Direction(v0);
            Aircraft a = spawner.SpawnAircraft(null, definition.unitPrefab, loadout, fuel, livery, pos.ToGlobal(),
                Quaternion.LookRotation(fwd.ToUnity()), v0.ToUnity(), null, hq,
                "WingCommand_" + Guid.NewGuid().ToString("N").Substring(0, 8), player.skill, player.bravery);
            if (a == null) return null;

            if (loadout == null && a.weaponManager != null) a.Networkloadout = a.weaponManager.SelectAIAircraftWeapons(carrier);
            return new GroundLaunch { Aircraft = a, Air = true, Spawn = new WingPose(pos, fwd) };
        }

        private Func<Vec3, bool> SpotTaken(FieldTraffic traffic) => at =>
        {
            if (traffic.Occupied(at, ServiceSpots.ClearRadius, -1)) return true;
            foreach (GroundLaunch g in groundPending)
                if (g.Traffic == traffic && (g.Spawn.Pos - at).Horizontal.Length < ServiceSpots.ClearRadius) return true;
            return false;
        };

        private void StepGroundLaunches()
        {
            for (int i = groundPending.Count - 1; i >= 0; i--)
            {
                GroundLaunch g = groundPending[i];

                if ((object)g.Aircraft == null)
                {
                    g.Aircraft = HangarCancellation.Delivery(g.Hangar, g.Before);
                    if ((object)g.Aircraft == null)
                    {
                        if (Time.time - g.Since > HangarSpawnTimeoutSeconds)
                        {
                            WingLog.Logger.LogWarning("[Spawn] a hangar never produced its aircraft; launch dropped");
                            groundPending.RemoveAt(i);
                            Drop(g);
                        }
                        continue;
                    }
                    WingLedger.MarkSandbox(g.Aircraft, g.Charge);
                    g.Since = Time.time;
                }
                if (g.Aircraft == null || g.Aircraft.disabled || g.Aircraft.Player != null ||
                    g.Aircraft.NetworkHQ != g.Charge.Hq || g.Aircraft.definition != g.Charge.Definition)
                {
                    groundPending.RemoveAt(i);
                    Drop(g);
                    continue;
                }
                Pilot p = AircraftReadout.PrimaryPilot(g.Aircraft);
                if (p == null || p.currentState == null)
                {
                    if (Time.time - g.Since > AdoptTimeoutSeconds)
                    {
                        WingLog.Logger.LogWarning("[Spawn] " + g.Aircraft.definition.unitName + " never initialised its AI; back to the reserve");
                        groundPending.RemoveAt(i);
                        Drop(g);
                    }
                    continue;
                }
                if (!g.Settling)
                {
                    g.Settling = true;
                    continue;
                }
                Vec3 at = g.Aircraft.GlobalPosition().ToVec3();
                float off = (at - g.Spawn.Pos).Horizontal.Length;
                if (off > 300f)
                    WingLog.Logger.LogWarning("[Spawn] " + g.Aircraft.definition.unitName + " appeared " + (off / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " km from its launch point at " + (g.Field != null ? g.Field.name : null));
                WingService wing = WingService.Instance;
                bool joined = false;
                groundPending.RemoveAt(i);
                try
                {
                    joined = wing != null && (g.Air ? wing.AdoptAir(g.Aircraft, g.Pilot)
                        : wing.AdoptGround(g.Aircraft, g.Traffic, g.Spawn, g.HangarIndex, g.StartNode, g.Pilot, g.TaxiPrefix));
                }
                catch (Exception ex)
                {
                    joined = wing?.IsMember(g.Aircraft) == true;
                    WingLog.Logger.LogError("[Spawn] field admission failed: " + ex);
                }
                if (joined)
                {
                    WingLedger.Joined(g.Aircraft, g.Charge);
                    WingMember m = wing.MemberOf(g.Aircraft);
                    if (m != null) joining.Add(new Joining { MemberId = m.Id, Type = g.Charge.Definition, Field = g.Field });
                }
                else
                {
                    WingLog.Logger.LogWarning("[Spawn] " + g.Aircraft.definition.unitName + " could not join the wing; cancelling the requisition");
                    Drop(g);
                }
            }
        }

        private void Clear()
        {
            pending.Clear();

            for (int i = groundPending.Count - 1; i >= 0; i--)
            {
                GroundLaunch launch = groundPending[i];
                groundPending.RemoveAt(i);
                try { Drop(launch); }
                catch (Exception ex) { WingLog.Logger.LogError("[Spawn] could not cancel field launch: " + ex); }
            }
            joining.Clear();
            settling.Clear();
            pendingSince.Clear();
        }
    }
}
