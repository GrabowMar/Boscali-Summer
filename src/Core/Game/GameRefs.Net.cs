using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Mirage;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// The part of the private member lookups for libraries around the game: BepInEx config entries, Mirage network identities
/// and spawn handlers, and URP volume stacks.
/// </summary>
internal static partial class GameRefs
{
    internal static class BepInExRefs
    {
        public static readonly PropertyInfo ConfigFileOrphanedEntries = typeof(ConfigFile).GetProperty(
            "OrphanedEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<ConfigFile, Dictionary<ConfigDefinition, string>> ConfigFileOrphanedEntriesRef =
            Reflect.FieldRef<ConfigFile, Dictionary<ConfigDefinition, string>>("<OrphanedEntries>k__BackingField");

        public static readonly FieldInfo ConfigEntryDescription = typeof(ConfigEntryBase).GetField(
            "<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<ConfigEntryBase, ConfigDescription> ConfigEntryDescriptionRef =
            Reflect.FieldRef<ConfigEntryBase, ConfigDescription>(ConfigEntryDescription);
    }

    internal static class MirageRefs
    {
        public static readonly FieldInfo NetworkIdentitySceneId = Reflect.Field(typeof(NetworkIdentity), "_sceneId");

        public static readonly AccessTools.FieldRef<NetworkIdentity, ulong> NetworkIdentitySceneIdRef =
            Reflect.FieldRef<NetworkIdentity, ulong>(NetworkIdentitySceneId);

        public static readonly FieldInfo NetworkIdentityHasSpawned = Reflect.Field(typeof(NetworkIdentity), "_hasSpawned");

        public static readonly AccessTools.FieldRef<NetworkIdentity, bool> NetworkIdentityHasSpawnedRef =
            Reflect.FieldRef<NetworkIdentity, bool>(NetworkIdentityHasSpawned);

        public static readonly MethodInfo ClientObjectManagerGetSpawnHandler = Reflect.TryMethod(
            typeof(ClientObjectManager), "GetSpawnHandler", new[] { typeof(int) });
    }

    internal static class UrpRefs
    {
        public static readonly FieldInfo CameraDataCachedVolumeStacks = typeof(UniversalAdditionalCameraData).GetField(
            "s_CachedVolumeStacks", BindingFlags.Static | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<List<VolumeStack>> CameraDataCachedVolumeStacksRef =
            StaticFieldRef<List<VolumeStack>>(CameraDataCachedVolumeStacks);

        public static readonly Func<List<VolumeStack>> ReadCachedVolumeStacks =
            CompileStaticFieldGetter<List<VolumeStack>>(CameraDataCachedVolumeStacks);

        public static readonly FieldInfo VolumeManagerDefaultStack = typeof(VolumeManager).GetField(
            "m_DefaultStack", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<VolumeManager, VolumeStack> VolumeManagerDefaultStackRef =
            Reflect.FieldRef<VolumeManager, VolumeStack>(VolumeManagerDefaultStack);

        public static readonly Func<object, VolumeStack> ReadVolumeManagerDefaultStack =
            CompileObjectFieldGetter<VolumeStack>(typeof(VolumeManager), VolumeManagerDefaultStack);

        public static readonly MethodInfo CameraDataGetOrCreateVolumeStack = Reflect.TryMethod(
            typeof(UniversalAdditionalCameraData), "GetOrCreateVolumeStack");
    }
}
