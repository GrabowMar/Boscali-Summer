using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Tests.Suites;

internal static class ContentManifestTests
{
    // The shape of the content bundle's patch_manifest.json, BOM included.
    private const string Json = "\uFEFF" + @"{
      ""modName"": ""Boscali Summer assets"", ""schemaVersion"": 3,
      ""Patches"": [
        { ""GameAsset"": { ""id"": ""x"", ""asset"": { ""locator"": ""fire_med"", ""name"": ""fire_med"", ""type"": ""UnityEngine.GameObject, UnityEngine.CoreModule"" },
            ""hierarchyPath"": """", ""componentType"": """", ""componentIndex"": 0, ""memberPath"": """" },
          ""SourceBundle"": """",
          ""PatchLocations"": [
            { ""id"": ""a"", ""asset"": { ""locator"": ""Assets/Pack/Ship.prefab"", ""name"": ""Ship"", ""type"": ""UnityEngine.GameObject, UnityEngine.CoreModule"" },
              ""hierarchyPath"": ""hull/bow"", ""componentType"": ""ShipPart, Assembly-CSharp"", ""componentIndex"": 1, ""memberPath"": ""damageEffects[1].prefab"" },
            { ""id"": ""b"", ""asset"": { ""locator"": ""Assets/Pack/Def.asset"", ""name"": ""Def"", ""type"": ""MissileDefinition, Assembly-CSharp"" },
              ""hierarchyPath"": """", ""componentType"": """", ""componentIndex"": 0, ""memberPath"": ""mapIcon"" } ] },
        { ""GameAsset"": { ""asset"": { ""name"": ""unused"", ""type"": ""UnityEngine.Mesh, UnityEngine.CoreModule"" } }, ""PatchLocations"": [] } ],
      ""Ops"": [
        { ""opId"": ""OpAddWeaponToHardpoint"", ""payloadJson"": ""{\""weaponJsonKey\"":\""VG_Pod\"",\""aircraft\"":[{\""aircraftJsonKey\"":\""CAS1\"",\""hardpointIndices\"":[0,2]},{\""aircraftJsonKey\"":\""Empty\"",\""hardpointIndices\"":[]}]}"" },
        { ""opId"": ""OpAddToEncyclopedia"", ""payloadJson"": ""{\""entries\"":[{\""locator\"":\""Assets/Pack/WM.asset\"",\""name\"":\""WM\"",\""type\"":\""WeaponMount, Assembly-CSharp\""}]}"" },
        { ""opId"": ""OpAddMissions"", ""payloadJson"": ""{}"" } ],
      ""Addressables"": [] }";

    public static void Run()
    {
        TestRunner.BeginSuite("9. Core.Game.ContentManifest (pack manifest, member paths, entry order)");

        TestRunner.Run("Parse reads fix-ups, encyclopedia entries and hardpoint ops; other ops are reported, not applied", () =>
        {
            ContentManifest m = ContentManifest.Parse(Json);
            TestRunner.Assert(m != null, "manifest with a BOM parses");
            TestRunner.AssertEqual(1, m.Fixups.Count, "a patch without locations is dropped");
            TestRunner.AssertEqual("fire_med", m.Fixups[0].Game.Name);
            TestRunner.AssertEqual("UnityEngine.GameObject, UnityEngine.CoreModule", m.Fixups[0].Game.Type);
            TestRunner.AssertEqual(2, m.Fixups[0].Targets.Count);
            ContentManifest.Target t = m.Fixups[0].Targets[0];
            TestRunner.AssertEqual("Assets/Pack/Ship.prefab", t.Asset.Locator);
            TestRunner.AssertEqual("hull/bow", t.HierarchyPath);
            TestRunner.AssertEqual("ShipPart, Assembly-CSharp", t.ComponentType);
            TestRunner.AssertEqual(1, t.ComponentIndex);
            TestRunner.AssertEqual("damageEffects[1].prefab", t.MemberPath);
            TestRunner.AssertEqual("", m.Fixups[0].Targets[1].ComponentType, "asset-level target");

            TestRunner.AssertEqual(1, m.Entries.Count);
            TestRunner.AssertEqual("Assets/Pack/WM.asset", m.Entries[0].Locator);
            TestRunner.AssertEqual("WeaponMount, Assembly-CSharp", m.Entries[0].Type);

            TestRunner.AssertEqual(1, m.Hardpoints.Count);
            TestRunner.AssertEqual("VG_Pod", m.Hardpoints[0].Weapon);
            TestRunner.AssertEqual(1, m.Hardpoints[0].Aircraft.Count, "a target without indices is dropped");
            TestRunner.AssertEqual("CAS1", m.Hardpoints[0].Aircraft[0].Key);
            TestRunner.AssertEqual("0,2", string.Join(",", m.Hardpoints[0].Aircraft[0].Value));

            TestRunner.AssertEqual("OpAddMissions", string.Join(",", m.UnknownOps));
            TestRunner.Assert(ContentManifest.Parse("not json") == null, "junk gives null");
            TestRunner.Assert(ContentManifest.Parse(null) == null, "null gives null");
            TestRunner.AssertEqual(0, ContentManifest.Parse("{}").Fixups.Count, "empty manifest is empty");
        });

        TestRunner.Run("TryParsePath splits dotted and indexed member paths and rejects malformed ones", () =>
        {
            TestRunner.AssertEqual("sharedMesh", Show("sharedMesh"));
            TestRunner.AssertEqual("warhead airEffect", Show("warhead.airEffect"));
            TestRunner.AssertEqual("sharedMaterials #3", Show("sharedMaterials[3]"));
            TestRunner.AssertEqual("motors #0 destructEffects #12", Show("motors[0].destructEffects[12]"));
            TestRunner.AssertEqual("damageEffects #1 prefab", Show("damageEffects[1].prefab"));
            foreach (string bad in new[] { "", null, "a[", "a[x]", "a[-1]", "a[1", ".", "a[]" })
                TestRunner.Assert(!ContentManifest.TryParsePath(bad, out _), "rejects '" + bad + "'");
        });

        TestRunner.Run("Order sorts by jsonKey ordinal, then type name, whatever the input order", () =>
        {
            var entries = new List<(string Key, string Type)>
            {
                ("VG_b", "WeaponMount"), ("VG_B", "WeaponMount"), ("AB_x", "WeaponMount"),
                ("VG_B", "MissileDefinition"), ("BS_Feeder", "ShipDefinition"),
            };
            const string want = "AB_x:WeaponMount BS_Feeder:ShipDefinition VG_B:MissileDefinition VG_B:WeaponMount VG_b:WeaponMount";
            for (int rotation = 0; rotation < entries.Count; rotation++)
            {
                entries.Add(entries[0]);
                entries.RemoveAt(0);
                var sorted = new List<(string Key, string Type)>(entries);
                sorted.Sort((a, b) => ContentManifest.Order(a.Key, a.Type, b.Key, b.Type));
                TestRunner.AssertEqual(want, string.Join(" ", sorted.ConvertAll(e => e.Key + ":" + e.Type)), "rotation " + rotation);
            }
        });

        TestRunner.Run("BsaIndex.MountOverlay mounts appended 16-aligned v1 container, ignores plain files, and rejects corrupt trailers", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BoscaliOverlayTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string plainPath = Path.Combine(tempDir, "plain.dll");
                File.WriteAllBytes(plainPath, new byte[128]);
                var warnings = new List<string>();
                var plainIndex = new BsaIndex();
                TestRunner.Assert(!plainIndex.MountOverlay(plainPath, warnings.Add), "plain file without BSAPACK1 returns false");
                TestRunner.AssertEqual(0, plainIndex.Containers, "plain file mounts zero containers");
                TestRunner.AssertEqual(0, warnings.Count, "plain file produces zero warnings");

                byte[] payloadA = Encoding.UTF8.GetBytes("UnityFS\0fake-bundle");
                byte[] payloadB = Encoding.UTF8.GetBytes("hello-boscali");
                byte[] bsaBytes = BuildTestBsa(
                    ("Test.Alpha", 1, payloadA),
                    ("Test.Beta", 0, payloadB));

                const int prefixLen = 73; // deliberately not 16-byte aligned
                const int bsaOffset = 80; // next 16-byte boundary >= 64
                string overlayPath = Path.Combine(tempDir, "BoscaliSummer.dll");
                using (var ms = new MemoryStream())
                {
                    ms.Write(new byte[prefixLen], 0, prefixLen);
                    ms.Write(new byte[bsaOffset - prefixLen], 0, bsaOffset - prefixLen);
                    ms.Write(bsaBytes, 0, bsaBytes.Length);
                    ms.Write(BitConverter.GetBytes((ulong)bsaOffset), 0, 8);
                    ms.Write(BitConverter.GetBytes((ulong)bsaBytes.Length), 0, 8);
                    ms.Write(Encoding.ASCII.GetBytes("BSAPACK1"), 0, 8);
                    File.WriteAllBytes(overlayPath, ms.ToArray());
                }

                var overlayIndex = new BsaIndex();
                warnings.Clear();
                TestRunner.Assert(overlayIndex.MountOverlay(overlayPath, warnings.Add), "valid BSAPACK1 overlay mounts");
                TestRunner.AssertEqual(1, overlayIndex.Containers, "overlay counts as 1 container");
                TestRunner.AssertEqual(0, warnings.Count, "valid overlay emits no warnings");
                TestRunner.Assert(!string.IsNullOrEmpty(overlayIndex.Stamp), "overlay populates Stamp");

                TestRunner.Assert(overlayIndex.TryGet("Test.Alpha", out BsaIndex.Entry entryA), "Test.Alpha indexed");
                TestRunner.AssertEqual((byte)1, entryA.Kind, "Test.Alpha preserves bundle kind");
                TestRunner.Assert(entryA.Offset >= bsaOffset + 32 && (entryA.Offset & 15L) == 0, "Test.Alpha offset is >= base+32 and 16-aligned");
                TestRunner.AssertEqual(Convert.ToBase64String(payloadA), Convert.ToBase64String(overlayIndex.ReadBytes("Test.Alpha", 1024)), "Test.Alpha bytes match");

                TestRunner.Assert(overlayIndex.TryGet("Test.Beta", out BsaIndex.Entry entryB), "Test.Beta indexed");
                TestRunner.Assert(entryB.Offset >= bsaOffset + 32 && (entryB.Offset & 15L) == 0, "Test.Beta offset is >= base+32 and 16-aligned");
                TestRunner.AssertEqual(Convert.ToBase64String(payloadB), Convert.ToBase64String(overlayIndex.ReadBytes("Test.Beta", 1024)), "Test.Beta bytes match");

                // A release is two DLLs mounted into one index.
                byte[] mapPayload = Encoding.UTF8.GetBytes("a-map");
                byte[] mapBsa = BuildTestBsa(("Test.Map", 0, mapPayload));
                string mapsPath = Path.Combine(tempDir, "BoscaliSummer.Maps.dll");
                using (var ms = new MemoryStream())
                {
                    ms.Write(new byte[64]);
                    ms.Write(mapBsa);
                    ms.Write(BitConverter.GetBytes(64UL));
                    ms.Write(BitConverter.GetBytes((ulong)mapBsa.Length));
                    ms.Write(Encoding.ASCII.GetBytes("BSAPACK1"));
                    File.WriteAllBytes(mapsPath, ms.ToArray());
                }
                TestRunner.Assert(overlayIndex.MountOverlay(mapsPath, warnings.Add), "a second overlay mounts into the same index");
                TestRunner.AssertEqual(2, overlayIndex.Containers, "both files count");
                TestRunner.AssertEqual("a-map", Encoding.UTF8.GetString(overlayIndex.ReadBytes("Test.Map", 1024)), "second file's bytes match");
                TestRunner.AssertEqual(Convert.ToBase64String(payloadB), Convert.ToBase64String(overlayIndex.ReadBytes("Test.Beta", 1024)), "first file still reads");

                string corruptPath = Path.Combine(tempDir, "corrupt.dll");
                using (var ms = new MemoryStream())
                {
                    ms.Write(new byte[80], 0, 80);
                    ms.Write(bsaBytes, 0, bsaBytes.Length);
                    ms.Write(BitConverter.GetBytes((ulong)77), 0, 8); // misaligned offset
                    ms.Write(BitConverter.GetBytes((ulong)bsaBytes.Length), 0, 8);
                    ms.Write(Encoding.ASCII.GetBytes("BSAPACK1"), 0, 8);
                    File.WriteAllBytes(corruptPath, ms.ToArray());
                }

                var corruptIndex = new BsaIndex();
                warnings.Clear();
                TestRunner.Assert(!corruptIndex.MountOverlay(corruptPath, warnings.Add), "corrupt trailer returns false");
                TestRunner.AssertEqual(0, corruptIndex.Containers, "corrupt trailer mounts zero containers");
                TestRunner.AssertEqual(1, warnings.Count, "corrupt trailer logs one warning");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        });

        TestRunner.EndSuite();
    }

    private static byte[] BuildTestBsa(params (string Name, byte Kind, byte[] Payload)[] items)
    {
        using var data = new MemoryStream();
        data.Write(new byte[32], 0, 32);
        using var toc = new MemoryStream();
        foreach ((string name, byte kind, byte[] payload) in items)
        {
            while ((data.Position & 15L) != 0) data.WriteByte(0);
            long offset = data.Position;
            data.Write(payload, 0, payload.Length);
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            int recordLen = 52 + nameBytes.Length;
            toc.Write(BitConverter.GetBytes((ushort)recordLen), 0, 2);
            toc.WriteByte(kind);
            toc.WriteByte(0);
            toc.Write(BitConverter.GetBytes((ulong)offset), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)payload.Length), 0, 8);
            toc.Write(new byte[32], 0, 32);
            toc.Write(BitConverter.GetBytes((ushort)nameBytes.Length), 0, 2);
            toc.Write(nameBytes, 0, nameBytes.Length);
        }
        while ((data.Position & 15L) != 0) data.WriteByte(0);
        long tocOffset = data.Position;
        byte[] tocBytes = toc.ToArray();
        data.Write(tocBytes, 0, tocBytes.Length);
        byte[] full = data.ToArray();
        full[0] = 0x42; full[1] = 0x53; full[2] = 0x41; full[3] = 0;
        BitConverter.GetBytes((ushort)1).CopyTo(full, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(full, 6);
        BitConverter.GetBytes((ulong)tocOffset).CopyTo(full, 8);
        BitConverter.GetBytes((uint)tocBytes.Length).CopyTo(full, 16);
        BitConverter.GetBytes((uint)items.Length).CopyTo(full, 20);
        return full;
    }

    private static string Show(string path)
    {
        TestRunner.Assert(ContentManifest.TryParsePath(path, out List<ContentManifest.Segment> segments), "parses '" + path + "'");
        return string.Join(" ", segments.ConvertAll(s => s.Name ?? "#" + s.Index));
    }
}
