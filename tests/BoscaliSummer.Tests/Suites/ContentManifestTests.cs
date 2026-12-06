using System;
using System.Collections.Generic;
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

        TestRunner.EndSuite();
    }

    private static string Show(string path)
    {
        TestRunner.Assert(ContentManifest.TryParsePath(path, out List<ContentManifest.Segment> segments), "parses '" + path + "'");
        return string.Join(" ", segments.ConvertAll(s => s.Name ?? "#" + s.Index));
    }
}
