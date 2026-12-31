using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace BoscaliSummer
{
    internal sealed class Plugin
    {
        public const string PluginGuid = "com.marci.boscalisummer";
        public const string PluginVersion = "0.2.21";
        internal static ManualLogSource Logger { get; set; } = new ManualLogSource("BoscaliSummer.Tests");
    }
}

namespace BoscaliSummer.Core.Contracts
{
    internal interface IMiscTab { }
    internal interface IRadialMenuPage { }
    internal sealed class HangarPageEntry { }
}

namespace BoscaliSummer.Core.Modules
{
    internal sealed class MissionProfileModule : BoscaliExtension
    {
        private sealed class CoreGameCacheReset : BoscaliSummer.Core.Lifecycle.ISceneService
        {
            public void ResetForScene() => BoscaliSummer.Core.Game.MfdAirbaseFormatter.ClearCache();
        }

        public override string Id => "mission-profile";
        public override string DisplayName => "Mission start prompt";
        public override void Install(ModuleContext ctx)
        {
            ctx.AddRunner(new CoreGameCacheReset(), BoscaliSummer.Core.Lifecycle.TickMask.None, resetOrder: 10);
            ctx.OnTeardown(BoscaliSummer.Core.Game.MfdAirbaseFormatter.ClearCache);
        }
    }
}

namespace BoscaliSummer.Core.Effects
{
    using BoscaliSummer.Core.Modules;
    using BoscaliSummer.Core.Settings;

    internal static class CoreEffectsModules
    {
        public static FeatureModule[] Compose(SettingsRegistry settings) => Array.Empty<FeatureModule>();
    }

    internal static class AssetStore
    {
        internal static readonly List<string> MountedOverlays = new List<string>();
        internal static bool MountOverlay(string assemblyPath, Action<string> warning = null)
        {
            if (string.IsNullOrEmpty(assemblyPath)) return false;
            MountedOverlays.Add(assemblyPath);
            return true;
        }
        public static void ReleaseAll() => MountedOverlays.Clear();
    }
}

namespace BoscaliSummer.Core.Effects.Fx
{
    internal interface IClientEffect
    {
        string EffectId { get; }
        void ReleaseFx();
    }

    internal enum FxQuality
    {
        Low,
        Medium,
        High
    }

    internal static class FxBus
    {
        public static readonly List<IClientEffect> Registered = new List<IClientEffect>();
        private static FxQuality? userQuality;
        private static FxQuality? adaptiveCap;
        public static FxQuality Quality { get; set; } = FxQuality.High;
        public static FxQuality EffectiveQuality
        {
            get
            {
                FxQuality baseQuality = userQuality ?? Quality;
                return adaptiveCap.HasValue && adaptiveCap.Value < baseQuality ? adaptiveCap.Value : baseQuality;
            }
        }
        internal static void SetUserQuality(FxQuality? quality) => userQuality = quality;
        internal static void SetAdaptiveCap(FxQuality? quality) => adaptiveCap = quality;
        public static bool Register(IClientEffect effect)
        {
            if (effect == null) return false;
            Registered.Add(effect);
            return true;
        }
        public static void Unregister(IClientEffect effect) => Registered.Remove(effect);
        public static int Shutdown()
        {
            Registered.Clear();
            userQuality = null;
            adaptiveCap = null;
            Quality = FxQuality.High;
            return 0;
        }
    }

    internal static class FxVoiceBus
    {
        public static void Clear() { }
    }

    internal static class RenderCacheMaintenance
    {
        public static int ClearUnusedStacks(out string error)
        {
            error = null;
            return 0;
        }
    }
}

namespace BoscaliSummer.Core.Ai.Strategic
{
    using BoscaliSummer.Core.Lifecycle;

    internal sealed class ThreatPictureService : ITickRunner, ISceneService, IDisposable
    {
        public void Configure(IntelSettings settings) { }
        public void Tick(float dt) { }
        public void ResetForScene() { }
        public void Dispose() { }
    }
}

namespace BoscaliSummer.Core.Game
{
    internal enum CargoKind : byte { None, Cargo, Troops, Paratroopers, Glider }

    internal static class SideNames
    {
        public const string Bdf = "Boscali", Pala = "Primeva", Pmc = "PMC", Pirates = "Pirates";
    }

    internal static class MfdAirbaseFormatter
    {
        public static int ClearCacheCount { get; set; }
        public static void ClearCache() => ClearCacheCount++;
        public static string FormatRaw(string raw) => string.IsNullOrWhiteSpace(raw) ? "AIRBASE" : raw.Trim();
        public static string Format(Airbase airbase) => airbase == null ? "AIRBASE" : FormatRaw(airbase.name);
    }

    internal static class PlayerIdentity
    {
        public const ulong None = 0UL;
        public static Func<global::NuclearOption.Networking.Player, ulong> Resolver;
        public static ulong Of(global::NuclearOption.Networking.Player player) =>
            player == null ? None : Resolver != null ? Resolver(player) : 1UL;
    }

    internal static class GameRefs
    {
        internal static class BepInExRefs
        {
            public static readonly PropertyInfo ConfigFileOrphanedEntries = typeof(ConfigFile).GetProperty(
                "OrphanedEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            private static readonly FieldInfo ConfigFileOrphanedEntriesField = typeof(ConfigFile).GetField(
                "<OrphanedEntries>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

            public static readonly HarmonyLib.AccessTools.FieldRef<ConfigFile, Dictionary<ConfigDefinition, string>> ConfigFileOrphanedEntriesRef =
                HarmonyLib.AccessTools.MakeFieldRef<ConfigFile, Dictionary<ConfigDefinition, string>>(ConfigFileOrphanedEntriesField);

            public static readonly FieldInfo ConfigEntryDescription = typeof(ConfigEntryBase).GetField(
                "<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

            public static readonly HarmonyLib.AccessTools.FieldRef<ConfigEntryBase, ConfigDescription> ConfigEntryDescriptionRef =
                HarmonyLib.AccessTools.MakeFieldRef<ConfigEntryBase, ConfigDescription>(ConfigEntryDescription);
        }

        public static void ValidateStartup() { }
    }

    internal static class BoscaliMission
    {
        public static void Unregister() { }
    }

    internal sealed class BattleAutosave : BoscaliSummer.Core.Lifecycle.ITickRunner
    {
        public void Configure(ConfigEntry<int> minutes) { }
        public void Tick(float dt) { }
    }

    internal static class GameAccess
    {
        public static bool ServerActiveOverride { get; set; }
        public static global::NuclearOption.Networking.NetworkManagerNuclearOption NetworkManagerOverride { get; set; }
        public static bool IsServer() => ServerActiveOverride || (NetworkManagerOverride?.Server != null && NetworkManagerOverride.Server.Active);
        public static global::NuclearOption.Networking.NetworkManagerNuclearOption NetworkManagerOrNull => NetworkManagerOverride;
    }
}

namespace BoscaliSummer.Core.State
{
    internal enum PortraitRole
    {
        Pilot = 0,
        Commander = 1,
        Soldier = 2,
        Civilian = 3,
    }

    internal enum WingSortieIntent : byte { None, Destroy, Cover, Observe }

    internal enum WingSortieState : byte { None, Tasked, OnStation, Done, Failed, Recalled }

    internal static class CoreStateRegistry
    {
        public static void ResetAll() { }
        public static void ClearAllBindings() { }
    }

    internal static class WingRosterState
    {
        public static bool SquadAvailable => false;
        public static string SquadUnavailableReason => "not loaded";
    }
}

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal enum MemberDuty : byte { Formation, Engaged, Recovering, Defending, Grounded, Settled }

    [Flags]
    internal enum SnapshotFlags : byte { None = 0, FallingBehind = 1, Bingo = 2, Joker = 4, Winchester = 8, Damaged = 16 }

    internal struct SnapshotMember
    {
        public uint Id;
        public byte Slot, Behaviour, Duty, Fuel, Ammo, Flags, Element, Err10, Phase;
        public sbyte Closure;
    }
}

namespace BoscaliSummer.Core.Ui
{
    using BoscaliSummer.Core.Contracts;

    internal static class AvMotion
    {
        public static bool ReducedMotion => false;
    }

    internal sealed class MfdScreenStub
    {
        public bool isActive;
        public Transform transform = new Transform();
        public int CloseCount;
        public void CloseScreen(Vector3 pos) { isActive = false; CloseCount++; }
    }

    internal abstract class MfdPage
    {
        public ManualLogSource Log { get; set; }
        public MfdScreenStub Screen { get; set; }
        public int ResetCount { get; protected set; }
        public virtual void Reset() => ResetCount++;
    }

    internal sealed class SettingsMfdPanel : MfdPage
    {
        public static SettingsMfdPanel LastCreated { get; private set; }
        public SettingsMfdPanel(SettingsRegistry r, HostSettingsBoard h, ClientSettingsBoard c) => LastCreated = this;
        internal ModuleMetadata[] Systems { get; set; }
        public void Release() { }
    }

    internal sealed class MiscMfdPanel : MfdPage
    {
        public static MiscMfdPanel LastCreated { get; private set; }
        public MiscMfdPanel() => LastCreated = this;
    }

    internal sealed class MfdPageHost : ITickRunner, ISceneService, IDisposable
    {
        public void Tick(float dt) { }
        public void ResetForScene() { }
        public void Dispose() { }
    }

    internal sealed class UiSettingsBridge : ISceneService, IDisposable
    {
        public void Configure(UiSettings settings) { }
        public void ResetForScene() { }
        public void Dispose() { }
    }

    internal sealed class KeyHints : MonoBehaviour, ISceneService
    {
        public void Configure(BoscaliSummer.Core.Settings.SettingsRegistry settings, BoscaliSummer.Core.Settings.ClientSettingsBoard board) { }
        public void ResetForScene() { }
    }

    internal sealed class HelpMiscTab : BoscaliSummer.Core.Contracts.IMiscTab
    {
        public HelpMiscTab(KeyHints hints) { }
    }

    internal sealed class MiscWindow : MonoBehaviour, ISceneService
    {
        public void Configure(ConfigEntry<KeyCode> key) { }
        public void ResetForScene() { }
    }

    internal sealed class MissionPrompt : MonoBehaviour
    {
        public static MissionPrompt LastCreated { get; private set; }
        public ModuleMetadata[] Offered;
        public ClientSettingsBoard Board;
        public MissionPrompt() => LastCreated = this;
    }

    internal static class MfdPages
    {
        public static readonly List<MfdPage> Items = new List<MfdPage>();
        public static void Add(MfdPage page) => Items.Add(page);
        public static void Remove(MfdPage page) => Items.Remove(page);
    }

    internal static class MiscTabRegistry
    {
        public static readonly List<IMiscTab> Items = new List<IMiscTab>();
        public static void Add(IMiscTab tab) => Items.Add(tab);
        public static void Remove(IMiscTab tab) => Items.Remove(tab);
        public static void Clear() => Items.Clear();
    }

    internal static class HangarPageRegistry
    {
        public static readonly List<HangarPageEntry> Items = new List<HangarPageEntry>();
        public static void Add(HangarPageEntry page) => Items.Add(page);
        public static void Remove(HangarPageEntry page) => Items.Remove(page);
        public static void Clear() => Items.Clear();
    }

    internal static class RadialPageRegistry
    {
        public static readonly List<IRadialMenuPage> Items = new List<IRadialMenuPage>();
        public static void Add(IRadialMenuPage page) => Items.Add(page);
        public static void Remove(IRadialMenuPage page) => Items.Remove(page);
        public static void Clear() => Items.Clear();
    }
}

namespace BoscaliSummer.Core.Ai.Flight.Game
{
    using BoscaliSummer.Core.Math;

    internal static class FlightMath
    {
        public static Vec3 ToVec3(this Vector3 v) => new Vec3(v.x, v.y, v.z);
        public static Vec3 ToVec3(this GlobalPosition g) => new Vec3(g.x, g.y, g.z);
        public static Vector3 ToUnity(this Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        public static GlobalPosition ToGlobal(this Vec3 v) => new GlobalPosition(v.X, v.Y, v.Z);
    }
}

namespace HarmonyLib
{
    using System.Reflection.Emit;

    public static class AccessTools
    {
        public delegate ref F FieldRef<in T, F>(T instance = default);

        internal static FieldRef<T, F> MakeFieldRef<T, F>(FieldInfo field) where T : class
        {
            if (field == null) return null;
            var dm = new DynamicMethod(
                "FieldRef_" + field.Name,
                typeof(F).MakeByRefType(),
                new[] { typeof(T) },
                field.DeclaringType ?? typeof(T),
                skipVisibility: true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldflda, field);
            il.Emit(OpCodes.Ret);
            return (FieldRef<T, F>)dm.CreateDelegate(typeof(FieldRef<T, F>));
        }
    }

    public sealed class Patch
    {
        public string owner;
        public MethodInfo PatchMethod;
    }

    public sealed class Patches
    {
        public IEnumerable<Patch> Prefixes => Array.Empty<Patch>();
        public IEnumerable<Patch> Postfixes => Array.Empty<Patch>();
        public IEnumerable<Patch> Transpilers => Array.Empty<Patch>();
        public IEnumerable<Patch> Finalizers => Array.Empty<Patch>();
        public IEnumerable<string> Owners => Array.Empty<string>();
    }

    public sealed class Harmony
    {
        public string Id { get; }
        internal List<Type> PatchedTypes { get; } = new List<Type>();
        public Harmony(string id) => Id = id;
        public void PatchAll(Type type) => PatchedTypes.Add(type);
        public void UnpatchSelf() => PatchedTypes.Clear();
        public static IEnumerable<MethodBase> GetAllPatchedMethods() => Array.Empty<MethodBase>();
        public static Patches GetPatchInfo(MethodBase method) => null;
    }
}

namespace Mirage
{
    public sealed class NetworkMessageAttribute : Attribute { }

    public interface INetworkPlayer
    {
        void Send<T>(T message);
        bool IsHost { get; }
        bool IsConnected { get; }
        bool IsAuthenticated { get; }
        bool SceneIsReady { get; set; }
        bool HasCharacter { get; }
    }

    public sealed class MessageHandler
    {
        private readonly Dictionary<Type, Delegate> handlers = new Dictionary<Type, Delegate>();
        public void RegisterHandler<T>(Action<INetworkPlayer, T> handler, bool allowUnauthenticated) => handlers[typeof(T)] = handler;
        public void UnregisterHandler<T>() => handlers.Remove(typeof(T));
        public bool HasHandler<T>() => handlers.ContainsKey(typeof(T));
        public bool Dispatch<T>(INetworkPlayer sender, T message)
        {
            if (!handlers.TryGetValue(typeof(T), out Delegate fn) || fn is not Action<INetworkPlayer, T> typed)
                return false;
            typed(sender, message);
            return true;
        }
    }

    public sealed class NetworkServer
    {
        public bool Active { get; set; }
        public MessageHandler MessageHandler { get; set; }
        public readonly AuthEvent Authenticated = new AuthEvent();
        public IReadOnlyList<INetworkPlayer> AuthenticatedPlayers { get; set; } = Array.Empty<INetworkPlayer>();
        public void SendToAll<T>(T msg, bool authenticatedOnly = true, bool excludeLocalPlayer = true) { }
    }

    public sealed class NetworkClient
    {
        public bool Active { get; set; }
        public bool IsConnected { get; set; }
        public INetworkPlayer Player { get; set; }
        public MessageHandler MessageHandler { get; set; }
        public readonly AuthEvent Started = new AuthEvent();
    }

    public sealed class AuthEvent
    {
        private Action<INetworkPlayer> playerListeners;
        private Action simpleListeners;
        public void AddListener(Action<INetworkPlayer> cb) => playerListeners += cb;
        public void RemoveListener(Action<INetworkPlayer> cb) => playerListeners -= cb;
        public void AddListener(Action cb) => simpleListeners += cb;
        public void RemoveListener(Action cb) => simpleListeners -= cb;
        public void Invoke(INetworkPlayer player) => playerListeners?.Invoke(player);
        public void Invoke() => simpleListeners?.Invoke();
    }

    public static class MessagePacker
    {
        public static void RegisterMessage<T>() { }
    }
}

namespace Mirage.Serialization
{
    // Bytes in, the same bytes out: enough to check that a message is read back in the order it was written.
    public sealed class NetworkWriter
    {
        public readonly List<byte> Bytes = new List<byte>();
        public void WriteByte(byte value) => Bytes.Add(value);
        public void WritePackedUInt32(uint value) => Bytes.AddRange(BitConverter.GetBytes(value));
        public void WriteSingle(float value) => Bytes.AddRange(BitConverter.GetBytes(value));
    }

    public sealed class NetworkReader
    {
        private readonly byte[] bytes;
        public int Position { get; private set; }
        public NetworkReader(byte[] bytes) => this.bytes = bytes;
        public byte ReadByte() => bytes[Position++];
        public uint ReadPackedUInt32() => BitConverter.ToUInt32(bytes, (Position += 4) - 4);
        public float ReadSingle() => BitConverter.ToSingle(bytes, (Position += 4) - 4);
    }
    public static class Writer<T> { public static Action<NetworkWriter, T> Write; }
    public static class Reader<T> { public static Func<NetworkReader, T> Read; }
}

namespace NuclearOption.Networking
{
    public sealed class NetworkManagerNuclearOption
    {
        public Mirage.NetworkServer Server { get; set; }
        public Mirage.NetworkClient Client { get; set; }
    }

    public sealed class Player { }

    public static class NetworkPlayerStubExtensions
    {
        public static Func<Mirage.INetworkPlayer, Player> Resolver;
        public static bool TryGetPlayer<T>(this Mirage.INetworkPlayer peer, out T player) where T : class
        {
            player = Resolver != null ? Resolver(peer) as T : null;
            return player != null;
        }
    }
}

public struct GlobalPosition
{
    public float x, y, z;
    public GlobalPosition(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    public Vector3 ToLocalPosition() => new Vector3(x, y, z);
    public static Vector3 operator -(GlobalPosition a, GlobalPosition b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
    public static GlobalPosition operator +(GlobalPosition a, Vector3 b) => new GlobalPosition(a.x + b.x, a.y + b.y, a.z + b.z);
    public static GlobalPosition operator -(GlobalPosition a, Vector3 b) => new GlobalPosition(a.x - b.x, a.y - b.y, a.z - b.z);
}

public static class GlobalPosExt
{
    public static GlobalPosition GlobalPosition(this Transform t) => new GlobalPosition(t.position.x, t.position.y, t.position.z);
    public static GlobalPosition ToGlobalPosition(this Vector3 v) => new GlobalPosition(v.x, v.y, v.z);
}

public static class FastMath
{
    public static float Distance(GlobalPosition a, GlobalPosition b) => (a - b).magnitude;
    public static bool InRange(GlobalPosition a, GlobalPosition b, float r) => (a - b).sqrMagnitude <= r * r;
}

public class Unit : MonoBehaviour
{
    public FactionHQ NetworkHQ;
    public float maxRadius;
    public GlobalPosition GlobalPosition() => new GlobalPosition(transform.position.x, transform.position.y, transform.position.z);
}

public sealed class UnitPart : MonoBehaviour
{
    public float hitPoints;
}

public sealed class FactionHQ
{
    public bool TryGetNearestAirbase(Vector3 pos, out Airbase airbase, RunwayQuery query) { airbase = null; return false; }
    public Airbase GetNearestAirbase(Vector3 pos, RunwayQuery query) => null;
}

public enum RunwayQueryType { Landing, Vertical }

public struct RunwayQuery
{
    public RunwayQueryType RunwayType;
    public float MinSize, LandingSpeed;
    public bool TailHook;
}

public sealed class Airbase : MonoBehaviour
{
    public Transform center;
    public bool AttachedAirbase;
    public List<Runway> runways = new List<Runway>();
    public List<Hangar> hangars = new List<Hangar>();
    public Transform[] servicePoints;
    public List<VerticalLandingPoint> verticalLandingPoints = new List<VerticalLandingPoint>();
    public float GetRadius() => 1000f;
    public RoadPathfinding.RoadNetwork GetTaxiNetwork() => null;
    public bool TryRequestVerticalLanding(Aircraft a, RunwayQuery q, out VerticalLandingPoint pad) { pad = null; return false; }
    public Runway.RunwayUsage? RequestLanding(Aircraft a, RunwayQuery q) => null;
    public bool TryGetAttachedUnit(out Unit u) { u = null; return false; }

    public sealed class VerticalLandingPoint
    {
        public Transform point;
        public bool IsAvailable() => false;
        public GlobalPosition GetApproachPoint(Aircraft a) => default;
        public void RegisterLanding(Aircraft a) { }
        public Vector3 GetVelocity() => Vector3.zero;
        public Queue<Aircraft> GetLandingQueue() => null;
    }

    public sealed class Runway
    {
        public int index;
        public Transform Start, End;
        public float Length;
        public bool Reversable, Takeoff, Landing, Arrestor, SkiJump;
        public Transform[] entryPoints, exitPoints;
        public float GetWidth() => 30f;
        public bool IsSuitable(RunwayQuery q) => false;
        public void DeregisterLanding(Aircraft a) { }
        public Vector3 GetVelocity() => Vector3.zero;
        public Vector3 GetNearestPoint(Transform t, bool b) => Vector3.zero;
        public Vector3 GetNearestPoint(Vector3 p, bool b) => Vector3.zero;

        public struct RunwayUsage
        {
            public Runway Runway;
            public string GetName() => "";
            public Vector3 GetDirection() => Vector3.forward;
            public GlobalPosition GetTouchdownPoint() => default;
            public Vector3 GetGlideslopeAimpoint(Aircraft a, float r, float alt) => Vector3.zero;
            public GlobalPosition GetNearestGlideslopePoint(GlobalPosition p, float offset, float t) => default;
            public float GetGlideslopeError(Aircraft a, float t) => 0f;
            public Transform GetEnd() => null;
        }
    }
}

public sealed class Hangar
{
    public bool Available;
    public bool waitForOpenBeforeSpawn;
    public Transform GetSpawnTransform() => null;
}

public static class RoadPathfinding
{
    public sealed class RoadNetwork { public List<Road> roads = new List<Road>(); }
    public sealed class Road { public List<GlobalPosition> points = new List<GlobalPosition>(); }
}

public sealed class LandingGear
{
    public enum GearState { LockedExtended, LockedRetracted }
}

public sealed class ControlsFilter
{
    public bool ReverseThrust;
    public bool IsAutoHoverEnabled() => false;
    public void SetAutoHover(bool on) { }
}

public sealed class ControlInputs
{
    public float throttle, brake, pitch, roll, yaw, customAxis1;
}

public sealed class AircraftDefinition
{
    public float length;
    public Vector3 spawnOffset;
    public AircraftInfo aircraftInfo = new AircraftInfo();
}

public sealed class AircraftInfo
{
    public float maxWeight = 10000f;
}

public sealed class AircraftParameters
{
    public float landingSpeed, takeoffDistance, cornerSpeed, cruiseThrottle, turningRadius, shortLandingSpeed;
    public bool verticalLanding;
}

public class Autopilot
{
    public void AutoAim(GlobalPosition aim, bool a, bool b, bool c, float d, float e, bool f, float g, Vector3 h) { }
    public void AutoAim(GlobalPosition aim, float h, Vector3 d, Vector3 v, bool b) { }
    public void Hover(GlobalPosition p, float h, Vector3 d) { }
}

public sealed class AutopilotPlane : Autopilot { }

public sealed class RigidbodyStub { public Vector3 velocity; public Vector3 linearVelocity { get => velocity; set => velocity = value; } }

public sealed class Aircraft : Unit
{
    public Autopilot autopilot;
    public AircraftDefinition definition = new AircraftDefinition();
    public WeaponManager weaponManager;
    public Cockpit cockpit;
    public RigidbodyStub rb = new RigidbodyStub();
    public float radarAlt, speed;
    public bool flightAssist;
    public LandingGear.GearState gearState;
    public List<UnitPart> partLookup;
    public AircraftParameters GetAircraftParameters() => new AircraftParameters();
    public float GetMass() => 10000f;
    public ControlsFilter GetControlsFilter() => null;
    public void SetFlightAssist(bool on) { }
    public bool IsLanded() => false;
    public ControlInputs GetInputs() => new ControlInputs();
    public void FilterInputs() { }
    public void SetGear(bool down) { }
    public UnitPart[] GetComponentsInChildren<T>(bool includeInactive) => Array.Empty<UnitPart>();
}

public sealed class WeaponManager { public bool HasTailHook() => false; }
public sealed class Cockpit { public Transform xform = new Transform(); }

public sealed class LevelInfo
{
    public Vector3 GetWind(GlobalPosition p) => Vector3.zero;
}

public static class NetworkSceneSingleton<T> where T : class
{
    public static T i => null;
}
