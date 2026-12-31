using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BoscaliSummer.Tests.Suites;

internal static class ArchitectureGuardTests
{
    private static readonly Regex FindCallRegex = new(
        @"\b(FindObjectsOfType|FindObjectOfType|FindObjectsByType|FindAnyObjectByType|FindFirstObjectByType|Resources\.FindObjectsOfTypeAll|GameObject\.Find)\b",
        RegexOptions.Compiled);

    private static readonly Regex CatchHeaderRegex = new(
        @"\bcatch\b",
        RegexOptions.Compiled);

    private static readonly Regex CrossFeatureQualifiedRegex = new(
        @"\bBoscaliSummer\.Features\.([A-Za-z0-9_]+)\b",
        RegexOptions.Compiled);

    private static readonly Regex CrossFeatureRelativeRegex = new(
        @"(?<![A-Za-z0-9_.])Features\.([A-Za-z0-9_]+)\b",
        RegexOptions.Compiled);

    private static readonly Regex CoreFeatureRefRegex = new(
        @"\bBoscaliSummer\.Features\b|(?<![A-Za-z0-9_.])Features\.[A-Za-z0-9_]+",
        RegexOptions.Compiled);

    private static readonly Regex UiHotLayoutRebuildRegex = new(
        @"\b(?:Canvas\.ForceUpdateCanvases|LayoutRebuilder\.ForceRebuildLayoutImmediate)\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex UsingSystemLinqRegex = new(
        @"(?m)^\s*(?:global\s+)?using\s+System\.Linq\s*;",
        RegexOptions.Compiled);

    private static readonly Regex LinqHotAllocRegex = new(
        @"\.(?:ToArray|ToList|OrderBy|OrderByDescending|Where|Select)\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex ForbiddenUiLayoutComponentRegex = new(
        @"\bAddComponent\s*<\s*(?:UnityEngine\.UI\.)?(?:(?:Horizontal|Vertical|Grid)LayoutGroup|ContentSizeFitter)\s*>|\btypeof\s*\(\s*(?:UnityEngine\.UI\.)?(?:(?:Horizontal|Vertical|Grid)LayoutGroup|ContentSizeFitter)\s*\)",
        RegexOptions.Compiled);

    private static readonly Regex StringShaderPropRegex = new(
        @"\.(?:SetFloat|SetColor|SetVector|SetInt|SetTexture|GetFloat|GetColor|GetTexture|HasProperty)\s*\(\s*""_",
        RegexOptions.Compiled);

    private static readonly Regex AllocatingPhysicsRegex = new(
        @"\bPhysics\.(?:RaycastAll|OverlapSphere|OverlapBox|SphereCastAll)\s*\(",
        RegexOptions.Compiled);

    // An int that spells four capitals or digits, such as 0x42534334 "BSC4".
    private static readonly Regex FourLetterIdRegex = new(
        @"\b0x(?:3[0-9]|4[1-9A-Fa-f]|5[0-9Aa]){4}\b",
        RegexOptions.Compiled);

    private static readonly Regex AssetStoreNamesRegex = new(
        @"\bAssetStore\.Names\b",
        RegexOptions.Compiled);

    private sealed class ParsedPatchClass
    {
        public string FullName;
        public string RelativePath;
        public bool IsAbstract;
    }

    private sealed class RegistrationEntry
    {
        public string TypeToken;
        public string ModuleOwner;
        public string FileNamespace;
        public string OuterClass;
        public List<string> Usings;
        public string SourcePath;
    }

    private sealed class ExtensionUnitInfo
    {
        public string ClassName;
        public string RelativePath;
        public string FullPath;
        public string ModuleOwner;
        public string FeatureName;
        public bool IsCore;
        public string FileNamespace;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("7. Architecture & Code-Health Guards (src/**/*.cs)");

        string srcRoot = TestRepo.Path("src");
        string[] allCsFiles = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        Parallel.ForEach(allCsFiles, file => Clean(file));

        TestRunner.Run("Repo root resolution locates BoscaliSummer.csproj and src tree", () =>
        {
            TestRunner.Assert(File.Exists(TestRepo.Path("BoscaliSummer.csproj")), "BoscaliSummer.csproj exists at TestRepo.Root");
            TestRunner.Assert(allCsFiles.Length >= 100, $"expected >= 100 source files, found {allCsFiles.Length}");
        });

        TestRunner.Run("Invariant 1: Zero references to BoscaliSummer.Features inside src/Core/**", () =>
        {
            string coreRoot = Path.Combine(srcRoot, "Core");
            var violations = new List<string>();

            foreach (string file in allCsFiles)
            {
                if (!IsUnderDirectory(file, coreRoot)) continue;
                string stripped = Clean(file);
                string[] lines = stripped.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (CoreFeatureRefRegex.IsMatch(lines[i]))
                        violations.Add($"{Rel(srcRoot, file)}:{i + 1}: {lines[i].Trim()}");
                }
            }

            TestRunner.AssertEqual(0, violations.Count,
                $"Core -> Features reference(s) found:\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Every network prefab ID is written once, so no two objects share one", () =>
        {
            var owners = new Dictionary<string, string>();
            var violations = new List<string>();
            foreach (string file in allCsFiles)
                foreach (string line in Clean(file).Split('\n'))
                    foreach (Match match in FourLetterIdRegex.Matches(line))
                    {
                        // "BS.." and "VG.." are the mod's own IDs. Any other four letters may be a file signature.
                        string id = match.Value.ToUpperInvariant();
                        if (!id.StartsWith("0X4253") && !id.StartsWith("0X5647") && !line.Contains("Hash")) continue;
                        if (!owners.TryAdd(id, Rel(srcRoot, file)))
                            violations.Add($"{match.Value} in {Rel(srcRoot, file)} and {owners[id]}");
                    }

            TestRunner.Assert(owners.Count >= 60, $"expected >= 60 IDs, found {owners.Count}");
            TestRunner.AssertEqual(0, violations.Count, $"network ID used twice:\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 2: Zero direct cross-feature references between the feature modules", () =>
        {
            string featuresRoot = Path.Combine(srcRoot, "Features");
            string[] featureDirs = Directory.GetDirectories(featuresRoot)
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

            TestRunner.AssertEqual(ComposedExtensions(srcRoot), featureDirs.Length, "directories in src/Features against extensions composed in src/FeatureRegistry.cs");

            var dirToNamespaceSegment = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string dir in featureDirs)
            {
                string dirPath = Path.Combine(featuresRoot, dir);
                var segments = new HashSet<string>(StringComparer.Ordinal);
                foreach (string file in allCsFiles)
                {
                    if (!IsUnderDirectory(file, dirPath)) continue;
                    string stripped = Clean(file);
                    foreach (Match m in Regex.Matches(stripped, @"(?m)^\s*namespace\s+BoscaliSummer\.Features\.([A-Za-z0-9_]+)"))
                        segments.Add(m.Groups[1].Value);
                }
                TestRunner.AssertEqual(1, segments.Count, $"feature '{dir}' must map to 1 namespace segment");
                dirToNamespaceSegment[dir] = segments.First();
            }

            var violations = new List<string>();
            foreach (string dir in featureDirs)
            {
                string dirPath = Path.Combine(featuresRoot, dir);
                string ownSeg = dirToNamespaceSegment[dir];
                foreach (string file in allCsFiles)
                {
                    if (!IsUnderDirectory(file, dirPath)) continue;
                    string stripped = Clean(file);
                    string[] lines = stripped.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i];
                        foreach (Match m in CrossFeatureQualifiedRegex.Matches(line))
                        {
                            if (!string.Equals(m.Groups[1].Value, ownSeg, StringComparison.Ordinal))
                                violations.Add($"{Rel(srcRoot, file)}:{i + 1} (in {dir}/{ownSeg}): {line.Trim()}");
                        }
                        foreach (Match m in CrossFeatureRelativeRegex.Matches(line))
                        {
                            if (!string.Equals(m.Groups[1].Value, ownSeg, StringComparison.Ordinal))
                                violations.Add($"{Rel(srcRoot, file)}:{i + 1} (in {dir}/{ownSeg}): {line.Trim()}");
                        }
                    }
                }
            }

            TestRunner.AssertEqual(0, violations.Count,
                $"Cross-feature reference(s) found:\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 3: 100% [HarmonyPatch] registration in PatchTypes with zero duplicate ownership", () =>
        {
            var patchClasses = new Dictionary<string, ParsedPatchClass>(StringComparer.Ordinal);
            var duplicateDefinitions = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                foreach (ParsedPatchClass pc in ExtractHarmonyPatchClasses(stripped, rel))
                {
                    if (patchClasses.ContainsKey(pc.FullName))
                        duplicateDefinitions.Add($"{pc.FullName} in {pc.RelativePath} and {patchClasses[pc.FullName].RelativePath}");
                    else
                        patchClasses[pc.FullName] = pc;
                }
            }

            TestRunner.AssertEqual(0, duplicateDefinitions.Count,
                $"Duplicate [HarmonyPatch] class names: {string.Join(", ", duplicateDefinitions)}");
            TestRunner.Assert(patchClasses.Count >= 300,
                $"expected >= 300 [HarmonyPatch] classes, parsed {patchClasses.Count}");

            List<ExtensionUnitInfo> extensionUnits = DiscoverExtensionUnits(srcRoot, allCsFiles);
            TestRunner.Assert(extensionUnits.Count >= 30,
                $"expected >= 30 concrete ExtensionUnit subclasses across src, discovered {extensionUnits.Count}");

            var orphanedUnits = new List<string>();
            foreach (ExtensionUnitInfo unit in extensionUnits)
            {
                bool instantiated = false;
                var ctorRegex = new Regex(@"\bnew\s+" + Regex.Escape(unit.ClassName) + @"\s*\(");
                if (!unit.IsCore && !string.IsNullOrEmpty(unit.FeatureName))
                {
                    string moduleFile = Path.Combine(srcRoot, "Features", unit.FeatureName, unit.FeatureName + "Module.cs");
                    if (File.Exists(moduleFile) && ctorRegex.IsMatch(Clean(moduleFile)))
                        instantiated = true;
                }
                else
                {
                    foreach (string file in allCsFiles)
                    {
                        string rel = Rel(srcRoot, file);
                        if (!rel.StartsWith("Core/", StringComparison.Ordinal) ||
                            string.Equals(rel, unit.RelativePath, StringComparison.Ordinal))
                            continue;
                        if (!(rel.EndsWith("Module.cs", StringComparison.Ordinal) ||
                              string.Equals(rel, "Core/Effects/CoreEffectsModules.cs", StringComparison.Ordinal) ||
                              string.Equals(rel, "Core/BoscaliMod.cs", StringComparison.Ordinal)))
                            continue;
                        if (ctorRegex.IsMatch(Clean(file)))
                        {
                            instantiated = true;
                            break;
                        }
                    }
                }
                if (!instantiated)
                    orphanedUnits.Add($"{unit.ClassName} ({unit.RelativePath})");
            }
            TestRunner.AssertEqual(0, orphanedUnits.Count,
                $"Orphaned ExtensionUnit subclass(es) never instantiated in owning module:\n  {string.Join("\n  ", orphanedUnits)}");

            List<RegistrationEntry> registrations = CollectModulePatchRegistrations(srcRoot, allCsFiles, extensionUnits);
            TestRunner.Assert(registrations.Count >= 300,
                $"expected >= 300 PatchTypes registrations, parsed {registrations.Count}");

            var claimedByModule = new Dictionary<string, string>(StringComparer.Ordinal);
            var duplicateOwnership = new List<string>();
            var unresolvedRegistrations = new List<string>();
            var abstractRegistrations = new List<string>();

            foreach (RegistrationEntry reg in registrations)
            {
                string resolved = ResolvePatchType(reg, patchClasses);
                if (resolved == null)
                {
                    unresolvedRegistrations.Add($"{reg.SourcePath}: typeof({reg.TypeToken}) (owner {reg.ModuleOwner})");
                    continue;
                }

                if (patchClasses[resolved].IsAbstract)
                    abstractRegistrations.Add($"{resolved} in {reg.SourcePath}");

                if (claimedByModule.TryGetValue(resolved, out string previousOwner))
                    duplicateOwnership.Add($"{resolved}: claimed by '{previousOwner}' and '{reg.ModuleOwner}'");
                else
                    claimedByModule[resolved] = reg.ModuleOwner;
            }

            var unregistered = new List<string>();
            foreach (ParsedPatchClass pc in patchClasses.Values)
            {
                if (pc.IsAbstract) continue;
                if (!claimedByModule.ContainsKey(pc.FullName))
                    unregistered.Add($"{pc.FullName} ({pc.RelativePath})");
            }

            TestRunner.AssertEqual(0, unresolvedRegistrations.Count,
                $"Unresolved PatchTypes entries:\n  {string.Join("\n  ", unresolvedRegistrations)}");
            TestRunner.AssertEqual(0, abstractRegistrations.Count,
                $"Abstract [HarmonyPatch] registered:\n  {string.Join("\n  ", abstractRegistrations)}");
            TestRunner.AssertEqual(0, duplicateOwnership.Count,
                $"Duplicate patch ownership:\n  {string.Join("\n  ", duplicateOwnership)}");
            TestRunner.AssertEqual(0, unregistered.Count,
                $"Unregistered non-abstract [HarmonyPatch] class(es):\n  {string.Join("\n  ", unregistered)}");
        });

        TestRunner.Run("Invariant 4: Zero FindObjectsOfType*/Resources.FindObjectsOfTypeAll*/GameObject.Find inside Update/LateUpdate/FixedUpdate", () =>
        {
            int hotLoopMethodsSeen = 0;
            var violations = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                foreach (var (methodName, line, body) in ExtractUnityHotLoopMethods(stripped))
                {
                    hotLoopMethodsSeen++;
                    Match m = FindCallRegex.Match(body);
                    if (m.Success)
                        violations.Add($"{rel}:{line} ({methodName}): calls {m.Value}");
                }
            }

            TestRunner.Assert(hotLoopMethodsSeen >= 10,
                $"expected >= 10 Update/LateUpdate/FixedUpdate methods across src, found {hotLoopMethodsSeen}");
            TestRunner.AssertEqual(0, violations.Count,
                $"Hot-loop Find* call(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 5: Zero empty catch {} / catch (Exception) {} blocks across src/**/*.cs", () =>
        {
            int totalCatchBlocks = 0;
            var emptyCatches = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                foreach (var (line, body) in ExtractCatchBodies(stripped))
                {
                    totalCatchBlocks++;
                    string trimmed = body.Trim();
                    if (trimmed.Length == 0 || trimmed == ";")
                        emptyCatches.Add($"{rel}:{line}");
                }
            }

            TestRunner.Assert(totalCatchBlocks >= 20,
                $"expected >= 20 catch blocks scanned across src, found {totalCatchBlocks}");
            TestRunner.AssertEqual(0, emptyCatches.Count,
                $"Empty catch block(s) found:\n  {string.Join("\n  ", emptyCatches)}");
        });

        TestRunner.Run("Invariant 6: Every shortcut: marker comment includes an upgrade trigger / condition", () =>
        {
            int shortcutCount = 0;
            var invalid = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (!trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("///", StringComparison.Ordinal))
                        continue;

                    int idx = trimmed.IndexOf("shortcut:", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;

                    shortcutCount++;
                    var block = new StringBuilder();
                    block.Append(trimmed.Substring(idx + "shortcut:".Length).Trim());
                    int j = i + 1;
                    while (j < lines.Length)
                    {
                        string next = lines[j].TrimStart();
                        if (!next.StartsWith("//", StringComparison.Ordinal) ||
                            next.StartsWith("///", StringComparison.Ordinal) ||
                            next.IndexOf("shortcut:", StringComparison.OrdinalIgnoreCase) >= 0)
                            break;
                        string cont = next.Substring(2).Trim();
                        if (cont.Length == 0) break;
                        block.Append(' ').Append(cont);
                        j++;
                    }

                    string text = block.ToString().Trim();
                    if (!HasShortcutTrigger(text))
                        invalid.Add($"{rel}:{i + 1}: // shortcut: {text}");
                    i = j - 1;
                }
            }

            TestRunner.Assert(shortcutCount >= 1, "expected at least one shortcut: marker comment in src/");
            TestRunner.AssertEqual(0, invalid.Count,
                $"shortcut: comment(s) missing upgrade trigger/condition:\n  {string.Join("\n  ", invalid)}");
        });

        TestRunner.Run("Invariant 7: UI Perf Guard A — Zero ForceUpdateCanvases/ForceRebuildLayoutImmediate in UI hot loops", () =>
        {
            int uiHotMethodsSeen = 0;
            var violations = new List<string>();

            foreach (string file in allCsFiles)
            {
                if (!IsUiPresentationFile(srcRoot, file)) continue;
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                foreach (var (methodName, line, body) in ExtractUnityHotLoopMethods(stripped, includeUiRenderCallbacks: true))
                {
                    uiHotMethodsSeen++;
                    Match m = UiHotLayoutRebuildRegex.Match(body);
                    if (m.Success)
                        violations.Add($"{rel}:{line} ({methodName}): calls {m.Value.TrimEnd('(')}");
                }
            }

            TestRunner.Assert(uiHotMethodsSeen >= 10,
                $"expected >= 10 UI hot-loop methods across Core/Ui and Features/*/Presentation, found {uiHotMethodsSeen}");
            TestRunner.AssertEqual(0, violations.Count,
                $"UI hot-loop forced layout rebuild(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 8: UI Perf Guard B — Zero Find* and System.Linq allocations in UI Update/LateUpdate/FixedUpdate", () =>
        {
            int uiUpdateMethodsSeen = 0;
            var violations = new List<string>();

            foreach (string file in allCsFiles)
            {
                if (!IsUiPresentationFile(srcRoot, file)) continue;
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                bool hasLinq = UsingSystemLinqRegex.IsMatch(stripped);

                foreach (var (methodName, line, body) in ExtractUnityHotLoopMethods(stripped))
                {
                    uiUpdateMethodsSeen++;
                    Match findMatch = FindCallRegex.Match(body);
                    if (findMatch.Success)
                        violations.Add($"{rel}:{line} ({methodName}): calls {findMatch.Value}");

                    if (hasLinq)
                    {
                        Match linqMatch = LinqHotAllocRegex.Match(body);
                        if (linqMatch.Success)
                            violations.Add($"{rel}:{line} ({methodName}): LINQ hot allocation {linqMatch.Value.TrimEnd('(')}");
                    }
                }
            }

            TestRunner.Assert(uiUpdateMethodsSeen >= 10,
                $"expected >= 10 UI Update/LateUpdate/FixedUpdate methods, found {uiUpdateMethodsSeen}");
            TestRunner.AssertEqual(0, violations.Count,
                $"UI hot-loop Find*/LINQ violation(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 9: UI Perf Guard C — Zero AddComponent/typeof for LayoutGroup or ContentSizeFitter in UI", () =>
        {
            int uiFilesScanned = 0;
            var violations = new List<string>();

            foreach (string file in allCsFiles)
            {
                if (!IsUiPresentationFile(srcRoot, file)) continue;
                uiFilesScanned++;
                string rel = Rel(srcRoot, file);
                string stripped = Clean(file);
                string[] lines = stripped.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    Match m = ForbiddenUiLayoutComponentRegex.Match(lines[i]);
                    if (m.Success)
                        violations.Add($"{rel}:{i + 1}: {m.Value}");
                }
            }

            TestRunner.Assert(uiFilesScanned >= 20,
                $"expected >= 20 UI presentation files scanned, found {uiFilesScanned}");
            TestRunner.AssertEqual(0, violations.Count,
                $"Forbidden Unity layout component usage in UI:\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 10: AvionicsLib compiles >= 125 real src/ files with zero Features/NuclearOption/Mirage/BepInEx/HarmonyLib dependencies", () =>
        {
            // Verify Invariant 4/7/8 scanner also catches implicit-private Unity hot-loop methods (with or without attributes)
            var probe = ExtractUnityHotLoopMethods(
                "class Probe { void Update() { GameObject.Find(\"\"); } [Attr] void LateUpdate() { } void FixedUpdate() => GameObject.Find(\"\"); }");
            TestRunner.AssertEqual(3, probe.Count, "ExtractUnityHotLoopMethods detects implicit-private Update/LateUpdate/FixedUpdate");

            string avionicsProjPath = TestRepo.Path("tests", "AvionicsLib", "AvionicsLib.csproj");
            TestRunner.Assert(File.Exists(avionicsProjPath), "tests/AvionicsLib/AvionicsLib.csproj exists");
            string avionicsDir = Path.GetDirectoryName(avionicsProjPath);
            string projXml = File.ReadAllText(avionicsProjPath);

            var resolvedSrcFiles = new HashSet<string>(StringComparer.Ordinal);
            var missingIncludes = new List<string>();
            foreach (Match m in Regex.Matches(projXml, @"<Compile\s+Include\s*=\s*""([^""]+)"""))
            {
                string include = m.Groups[1].Value.Replace('\\', '/');
                if (!include.Contains("src/", StringComparison.Ordinal))
                    continue;

                if (include.Contains('*', StringComparison.Ordinal))
                {
                    string dirRel = Path.GetDirectoryName(include);
                    string pattern = Path.GetFileName(include);
                    string fullDir = Path.GetFullPath(Path.Combine(avionicsDir, dirRel ?? "."));
                    if (!Directory.Exists(fullDir))
                    {
                        missingIncludes.Add(include);
                        continue;
                    }
                    string[] matched = Directory.GetFiles(fullDir, pattern, SearchOption.TopDirectoryOnly);
                    if (matched.Length == 0)
                        missingIncludes.Add(include);
                    foreach (string f in matched)
                        resolvedSrcFiles.Add(Path.GetFullPath(f));
                }
                else
                {
                    string fullFile = Path.GetFullPath(Path.Combine(avionicsDir, include));
                    if (!File.Exists(fullFile))
                        missingIncludes.Add(include);
                    else
                        resolvedSrcFiles.Add(fullFile);
                }
            }

            TestRunner.AssertEqual(0, missingIncludes.Count,
                $"Missing AvionicsLib <Compile> target(s): {string.Join(", ", missingIncludes)}");
            TestRunner.Assert(resolvedSrcFiles.Count >= 125,
                $"expected >= 125 real src/ files in AvionicsLib.csproj, found {resolvedSrcFiles.Count}");

            var forbiddenRefRegex = new Regex(
                @"\b(?:BoscaliSummer\.Features|NuclearOption|Mirage|BepInEx|HarmonyLib)\b|(?<![A-Za-z0-9_.])Features\.[A-Za-z0-9_]+",
                RegexOptions.Compiled);
            var violations = new List<string>();

            foreach (string file in resolvedSrcFiles.OrderBy(p => p, StringComparer.Ordinal))
            {
                string stripped = Clean(file);
                string[] lines = stripped.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    Match m = forbiddenRefRegex.Match(lines[i]);
                    if (m.Success)
                        violations.Add($"{Rel(srcRoot, file)}:{i + 1}: references '{m.Value}'");
                }
            }

            TestRunner.AssertEqual(0, violations.Count,
                $"AvionicsLib isolation violation(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 11: All Feature *Module.cs & Core modules inherit BoscaliExtension, stay flat/independent/standalone, and all State hubs register in CoreStateRegistry", () =>
        {
            string featuresRoot = Path.Combine(srcRoot, "Features");
            string[] featureDirs = Directory.GetDirectories(featuresRoot)
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            TestRunner.AssertEqual(ComposedExtensions(srcRoot), featureDirs.Length, "directories in src/Features against extensions composed in src/FeatureRegistry.cs");

            var allowedLayers = new HashSet<string>(StringComparer.Ordinal)
            {
                "Domain", "Runtime", "Presentation", "Patches", "Visuals"
            };
            var moduleViolations = new List<string>();
            foreach (string dir in featureDirs)
            {
                string featurePath = Path.Combine(featuresRoot, dir);
                foreach (string layerPath in Directory.GetDirectories(featurePath).OrderBy(p => p, StringComparer.Ordinal))
                {
                    string layerName = Path.GetFileName(layerPath);
                    if (!allowedLayers.Contains(layerName))
                        moduleViolations.Add($"Features/{dir}/{layerName}: unexpected folder (allowed: Domain, Runtime, Presentation, Patches, Visuals)");
                    foreach (string nested in Directory.GetDirectories(layerPath, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        moduleViolations.Add($"{Rel(srcRoot, nested)}: nested subdirectory inside layer folder is forbidden");
                }

                string moduleFile = Path.Combine(featurePath, dir + "Module.cs");
                if (!File.Exists(moduleFile))
                {
                    moduleViolations.Add($"Missing {dir}/{dir}Module.cs");
                    continue;
                }
                string clean = Clean(moduleFile);
                if (!Regex.IsMatch(clean, $@"\bclass\s+{Regex.Escape(dir + "Module")}\s*:\s*BoscaliExtension\b"))
                    moduleViolations.Add($"{Rel(srcRoot, moduleFile)} must inherit from BoscaliExtension");
                if (Regex.IsMatch(clean, @"\boverride\s+string\s*\[\s*\]\s+Dependencies\b"))
                    moduleViolations.Add($"{Rel(srcRoot, moduleFile)} must not override Dependencies (depend only on Core)");
                if (Regex.IsMatch(clean, @"\b(?:SubSystems|LegacySubsystems)\b"))
                    moduleViolations.Add($"{Rel(srcRoot, moduleFile)} must not define or reference SubSystems/LegacySubsystems (modules are standalone units)");

                string ownSeg = string.Equals(dir, "Aircraft", StringComparison.Ordinal) ? "Airframes" : dir;
                foreach (string file in allCsFiles)
                {
                    if (!IsUnderDirectory(file, featurePath)) continue;
                    string rel = Rel(srcRoot, file);
                    string[] parts = rel.Split('/');
                    // Expected: Features/<Mod>/<File>.cs or Features/<Mod>/<Layer>/<File>.cs
                    string expectedNs;
                    if (parts.Length == 3)
                        expectedNs = $"BoscaliSummer.Features.{ownSeg}";
                    else if (parts.Length == 4 && allowedLayers.Contains(parts[2]))
                        expectedNs = $"BoscaliSummer.Features.{ownSeg}.{parts[2]}";
                    else
                        continue; // layout violation already reported above

                    string fileClean = Clean(file);
                    var nsDecls = new List<string>();
                    foreach (Match nm in Regex.Matches(fileClean, @"(?m)^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]"))
                        nsDecls.Add(nm.Groups[1].Value);

                    if (nsDecls.Count == 0)
                        moduleViolations.Add($"{rel}: missing namespace declaration (expected '{expectedNs}')");
                    else
                    {
                        foreach (string declared in nsDecls)
                        {
                            if (!string.Equals(declared, expectedNs, StringComparison.Ordinal))
                                moduleViolations.Add($"{rel}: namespace '{declared}' must be canonical '{expectedNs}'");
                        }
                    }

                    // Plain `using <Ns>;` only — leave `using static`, `using Alias =`, and `using (...)` untouched.
                    var seenUsings = new Dictionary<string, int>(StringComparer.Ordinal);
                    string[] lines = fileClean.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        Match um = Regex.Match(lines[i], @"^\s*using\s+([A-Za-z0-9_.]+)\s*;\s*$");
                        if (!um.Success) continue;
                        string usedNs = um.Groups[1].Value;
                        if (seenUsings.TryGetValue(usedNs, out int firstLine))
                            moduleViolations.Add($"{rel}:{i + 1}: duplicate plain using '{usedNs};' (first on line {firstLine})");
                        else
                            seenUsings[usedNs] = i + 1;

                        if (string.Equals(usedNs, expectedNs, StringComparison.Ordinal) &&
                            nsDecls.Count == 1 &&
                            string.Equals(nsDecls[0], expectedNs, StringComparison.Ordinal))
                            moduleViolations.Add($"{rel}:{i + 1}: redundant self-referencing using '{usedNs};'");
                    }
                }
            }

            string missionProfileMod = Path.Combine(srcRoot, "Core", "Modules", "MissionProfileModule.cs");
            if (!Regex.IsMatch(Clean(missionProfileMod), @"\bclass\s+MissionProfileModule\s*:\s*BoscaliExtension\b"))
                moduleViolations.Add("Core/Modules/MissionProfileModule.cs must inherit from BoscaliExtension");

            string coreEffectsMod = Path.Combine(srcRoot, "Core", "Effects", "CoreEffectsModules.cs");
            int coreEffectsExtCount = Regex.Matches(Clean(coreEffectsMod), @"\bclass\s+[A-Za-z0-9_]+CoreModule\s*:\s*BoscaliExtension\b").Count;
            if (coreEffectsExtCount < 3)
                moduleViolations.Add($"Core/Effects/CoreEffectsModules.cs expected >= 3 BoscaliExtension subclasses, found {coreEffectsExtCount}");

            TestRunner.AssertEqual(0, moduleViolations.Count,
                $"BoscaliExtension / layout / namespace / independence violation(s):\n  {string.Join("\n  ", moduleViolations)}");

            string stateDir = Path.Combine(srcRoot, "Core", "State");
            string registryFile = Path.Combine(stateDir, "CoreStateRegistry.cs");
            string registryClean = Clean(registryFile);
            var registeredStateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(registryClean, @"\bStateHub\.Register\s*\(\s*nameof\s*\(\s*([A-Za-z0-9_]+)\s*\)"))
                registeredStateNames.Add(m.Groups[1].Value);

            TestRunner.Assert(registeredStateNames.Count >= 25,
                $"expected >= 25 StateHub registrations in CoreStateRegistry.cs, found {registeredStateNames.Count}");

            var stateViolations = new List<string>();
            foreach (string stateFile in Directory.GetFiles(stateDir, "*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
            {
                string fileName = Path.GetFileName(stateFile);
                if (fileName == "CoreStateRegistry.cs" || fileName == "StateHub.cs")
                    continue;

                string clean = Clean(stateFile);
                bool hasReset = Regex.IsMatch(clean, @"\bstatic\s+void\s+ResetForScene\s*\(");
                bool hasClear = Regex.IsMatch(clean, @"\bstatic\s+void\s+ClearBindings\s*\(");
                if (!hasReset && !hasClear)
                    continue;

                string hubName = Path.GetFileNameWithoutExtension(stateFile);
                if (!hasReset || !hasClear)
                    stateViolations.Add($"Core/State/{fileName}: must declare both ResetForScene() and ClearBindings() (Reset={hasReset}, Clear={hasClear})");
                if (!registeredStateNames.Contains(hubName))
                    stateViolations.Add($"Core/State/{fileName}: '{hubName}' is missing from CoreStateRegistry.EnsureRegistered()");
            }

            TestRunner.AssertEqual(0, stateViolations.Count,
                $"StateHub completeness violation(s):\n  {string.Join("\n  ", stateViolations)}");
        });

        TestRunner.Run("Invariant 12: C# 12 syntax, balanced delimiters, and netstandard2.1 API compatibility across all src/**/*.cs", () =>
        {
            var net8OnlyRegex = new Regex(
                @"\b(?:CollectionsMarshal|FrozenDictionary|FrozenSet|SearchValues|TimeProvider)\b|\b(?:ArgumentNullException|ObjectDisposedException|ArgumentOutOfRangeException)\.ThrowIf[A-Za-z]*\s*\(|\bRandom\.Shared\b|\binit\s*;",
                RegexOptions.Compiled);

            var syntaxViolations = new ConcurrentBag<string>();
            Parallel.ForEach(allCsFiles, file =>
            {
                string rel = Rel(srcRoot, file);
                string raw = File.ReadAllText(file);
                string lexErr = VerifyLexicalAndDelimiterBalance(raw);
                if (lexErr != null)
                    syntaxViolations.Add($"{rel}: {lexErr}");

                string clean = Clean(file);
                string[] lines = clean.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    Match m = net8OnlyRegex.Match(lines[i]);
                    if (m.Success)
                        syntaxViolations.Add($"{rel}:{i + 1}: netstandard2.1-incompatible token '{m.Value}'");
                }
            });

            if (TryVerifyWithRoslynCSharp12(srcRoot, allCsFiles, out List<string> roslynErrors))
            {
                foreach (string err in roslynErrors)
                    syntaxViolations.Add(err);
            }

            string[] ordered = syntaxViolations.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            TestRunner.AssertEqual(0, ordered.Length,
                $"Syntax / delimiter / netstandard2.1 violation(s):\n  {string.Join("\n  ", ordered)}");
        });

        TestRunner.Run("Invariant 13: Zero string-literal shader property calls (\".Set*/Get*/HasProperty(\\\"_...\")\") across src/**/*.cs", () =>
        {
            TestRunner.Assert(
                StringShaderPropRegex.IsMatch(StripCommentsPreservingStrings("mat.SetFloat(\"_BaseMap\", 1f);")),
                "scanner detects active string-literal shader call");
            TestRunner.Assert(
                !StringShaderPropRegex.IsMatch(StripCommentsPreservingStrings("// mat.SetFloat(\"_BaseMap\", 1f);\n/* mat.HasProperty(\"_Color\") */")),
                "scanner ignores commented-out shader examples");

            var violations = new List<string>();
            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string stripped = StripCommentsPreservingStrings(File.ReadAllText(file));
                string[] lines = stripped.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    Match m = StringShaderPropRegex.Match(lines[i]);
                    if (m.Success)
                        violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }

            TestRunner.AssertEqual(0, violations.Count,
                $"String-literal shader property call(s) found (use ShaderIds.* / Shader.PropertyToID):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 14: Zero allocating multi-hit Physics queries and zero external AssetStore.Names scans across src/**/*.cs", () =>
        {
            var physicsViolations = new List<string>();
            var assetNamesViolations = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                bool isAssetStore = string.Equals(rel, "Core/Effects/AssetStore.cs", StringComparison.Ordinal);
                string stripped = Clean(file);
                string[] lines = stripped.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    Match pm = AllocatingPhysicsRegex.Match(lines[i]);
                    if (pm.Success)
                        physicsViolations.Add($"{rel}:{i + 1}: {pm.Value.TrimEnd('(')}");

                    if (!isAssetStore && AssetStoreNamesRegex.IsMatch(lines[i]))
                        assetNamesViolations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }

            TestRunner.AssertEqual(0, physicsViolations.Count,
                $"Allocating multi-hit Physics call(s) found (use Physics.*NonAlloc):\n  {string.Join("\n  ", physicsViolations)}");
            TestRunner.AssertEqual(0, assetNamesViolations.Count,
                $"External AssetStore.Names scan(s) found (use AssetStore.WithPrefix):\n  {string.Join("\n  ", assetNamesViolations)}");
        });

        TestRunner.Run("Invariant 15: Mirage 16-bit wire-ID uniqueness, zero stale pre-overhaul symbols, Core Math shadow safety, and Unity Object ?. safety", () =>
        {
            var msgRegRegex = new Regex(
                @"\b(?:AddNetMessage|RegisterMessage|AddHostCommand|AddServerBroadcast)\s*<\s*([A-Za-z_][A-Za-z0-9_]*)\s*>",
                RegexOptions.Compiled);
            var structDeclRegex = new Regex(
                @"\bstruct\s+([A-Za-z_][A-Za-z0-9_]*)\b",
                RegexOptions.Compiled);
            var staleSymbolRegex = new Regex(
                @"\b(?:UiScheduler|MapInkOverlay|RoadPathfinderAStarPatch|RoadPathfindPatch)\b|\bAvTheme\.Truncate\b|\bGameAccess\.MfdAvailable\b",
                RegexOptions.Compiled);
            var mathAliasRegex = new Regex(
                @"\busing\s+Math\s*=\s*System\.Math\s*;",
                RegexOptions.Compiled);
            var unqualMathRegex = new Regex(
                @"(?<![.\w])Math\.(?:Abs|Min|Max|Clamp|Round|Floor|Ceiling|Sqrt|Sin|Cos|Atan2|Pow|Log|Exp|Sign|PI|Tau)\b",
                RegexOptions.Compiled);
            var unityNullCondRegex = new Regex(
                @"(?:\bGetComponent(?:InChildren|InParent)?\s*<[^>]+>\s*\([^)]*\)\s*\?\.|\.(?:gameObject|transform|rectTransform)\s*\?\.)",
                RegexOptions.Compiled);

            TestRunner.Assert(
                unityNullCondRegex.IsMatch(StripCommentsAndStrings("go.transform?.position")),
                "Unity ?. scanner detects active transform?. call");
            TestRunner.Assert(
                !unityNullCondRegex.IsMatch(StripCommentsAndStrings("// go.transform?.position")),
                "Unity ?. scanner ignores commented-out transform?. example");

            var genericParams = new HashSet<string>(StringComparer.Ordinal) { "T", "TMsg", "TIntent", "TState" };
            var messageNames = new HashSet<string>(StringComparer.Ordinal);
            var structsByName = new Dictionary<string, List<(string FullName, string RelPath)>>(StringComparer.Ordinal);
            var staleViolations = new List<string>();
            var mathViolations = new List<string>();
            var unityNullViolations = new List<string>();

            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string clean = Clean(file);
                string ns = ExtractPrimaryNamespace(clean);

                foreach (Match m in msgRegRegex.Matches(clean))
                {
                    string name = m.Groups[1].Value;
                    if (!genericParams.Contains(name))
                        messageNames.Add(name);
                }

                foreach (Match m in structDeclRegex.Matches(clean))
                {
                    string name = m.Groups[1].Value;
                    string fullName = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
                    if (!structsByName.TryGetValue(name, out var list))
                    {
                        list = new List<(string, string)>();
                        structsByName[name] = list;
                    }
                    list.Add((fullName, rel));
                }

                Match sm = staleSymbolRegex.Match(clean);
                if (sm.Success)
                    staleViolations.Add($"{rel}:{CountLinesUpTo(clean, sm.Index)}: {sm.Value}");

                if (rel.StartsWith("Core/", StringComparison.Ordinal) &&
                    !rel.StartsWith("Core/Math/", StringComparison.Ordinal) &&
                    !mathAliasRegex.IsMatch(clean))
                {
                    foreach (Match mm in unqualMathRegex.Matches(clean))
                        mathViolations.Add($"{rel}:{CountLinesUpTo(clean, mm.Index)}: {mm.Value}");
                }

                foreach (Match um in unityNullCondRegex.Matches(clean))
                    unityNullViolations.Add($"{rel}:{CountLinesUpTo(clean, um.Index)}: {um.Value}");
            }

            TestRunner.Assert(messageNames.Count >= 80,
                $"expected >= 80 distinct registered Mirage messages, found {messageNames.Count}");

            var wireViolations = new List<string>();
            var idOwners = new Dictionary<int, string>();
            foreach (string msg in messageNames.OrderBy(n => n, StringComparer.Ordinal))
            {
                if (!structsByName.TryGetValue(msg, out var decls) || decls.Count != 1)
                {
                    int found = decls != null ? decls.Count : 0;
                    wireViolations.Add($"message '{msg}' expected 1 struct declaration, found {found}");
                    continue;
                }

                string fullName = decls[0].FullName;
                int hash = 23;
                foreach (char c in fullName)
                    hash = unchecked(hash * 31 + c);
                int id = hash & 0xFFFF;
                if (idOwners.TryGetValue(id, out string existing))
                    wireViolations.Add($"Mirage 16-bit ID {id} collision between '{existing}' and '{fullName}' ({decls[0].RelPath})");
                else
                    idOwners[id] = fullName;
            }

            TestRunner.AssertEqual(0, wireViolations.Count,
                $"Mirage wire-ID / struct violation(s):\n  {string.Join("\n  ", wireViolations)}");
            TestRunner.AssertEqual(0, staleViolations.Count,
                $"Stale pre-overhaul symbol(s) found:\n  {string.Join("\n  ", staleViolations)}");
            TestRunner.AssertEqual(0, mathViolations.Count,
                $"Unqualified Math.* in Core/ (qualify System.Math.* or alias):\n  {string.Join("\n  ", mathViolations)}");
            TestRunner.AssertEqual(0, unityNullViolations.Count,
                $"Unity Object null-conditional (?.) call(s) found:\n  {string.Join("\n  ", unityNullViolations)}");
        });

        TestRunner.Run("Invariant 16: Repo cleanliness, PluginVersion parity, hierarchical AGENTS.md/SKILL.md completeness, and live relative doc links", () =>
        {
            string repoRoot = TestRepo.Root;
            string[] forbiddenRoot = { "tools", "reports", "docs", ".nomodkit", ".audition", ".claude", "output", "scratch", "tmp" };
            var cleanViolations = new List<string>();
            foreach (string entry in forbiddenRoot)
            {
                string full = Path.Combine(repoRoot, entry);
                if (File.Exists(full) || Directory.Exists(full))
                    cleanViolations.Add($"forbidden root entry: {entry}");
            }

            var forbiddenSrcDirs = new HashSet<string>(StringComparer.Ordinal) { "Editor", "Blender", "Artwork", "Previews" };
            var forbiddenSrcExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { ".py", ".ps1", ".sh", ".bat", ".cmd", ".blend", ".blend1", ".log", ".pyc" };
            foreach (string dir in Directory.GetDirectories(srcRoot, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(dir);
                if (forbiddenSrcDirs.Contains(name))
                    cleanViolations.Add($"forbidden dir under src/: {Rel(srcRoot, dir)}");
            }
            foreach (string file in Directory.GetFiles(srcRoot, "*", SearchOption.AllDirectories))
            {
                if (forbiddenSrcExts.Contains(Path.GetExtension(file)))
                    cleanViolations.Add($"forbidden file extension under src/: {Rel(srcRoot, file)}");
            }
            TestRunner.AssertEqual(0, cleanViolations.Count,
                $"Repo cleanliness violation(s):\n  {string.Join("\n  ", cleanViolations)}");

            // Version parity
            string csproj = File.ReadAllText(Path.Combine(repoRoot, "BoscaliSummer.csproj"));
            string plugin = File.ReadAllText(Path.Combine(srcRoot, "Plugin.cs"));
            Match ver = Regex.Match(csproj, @"<Version>([^<]+)</Version>");
            Match aver = Regex.Match(csproj, @"<AssemblyVersion>([^<]+)</AssemblyVersion>");
            Match pver = Regex.Match(plugin, @"PluginVersion\s*=\s*""([^""]+)""");
            Match lver = Regex.Match(plugin, @"LoaderVersion\s*=\s*""([^""]+)""");
            TestRunner.Assert(ver.Success && pver.Success && ver.Groups[1].Value == pver.Groups[1].Value,
                $"Version mismatch: csproj='{ver.Groups[1].Value}' vs PluginVersion='{pver.Groups[1].Value}'");
            TestRunner.Assert(aver.Success && lver.Success && aver.Groups[1].Value == lver.Groups[1].Value,
                $"AssemblyVersion mismatch: csproj='{aver.Groups[1].Value}' vs LoaderVersion='{lver.Groups[1].Value}'");

            // Required docs & hierarchical AGENTS.md guides
            var expectedDocs = new List<string>
            {
                Path.Combine(repoRoot, "llms.txt"),
                Path.Combine(repoRoot, "AGENTS.md"),
                Path.Combine(repoRoot, "tests", "AvionicsLib", "README.md"),
                Path.Combine(repoRoot, ".agents", "skills.json"),
                Path.Combine(srcRoot, "Core", "AGENTS.md"),
                Path.Combine(srcRoot, "Features", "AGENTS.md"),
            };
            foreach (string featDir in Directory.GetDirectories(Path.Combine(srcRoot, "Features")).OrderBy(p => p, StringComparer.Ordinal))
                expectedDocs.Add(Path.Combine(featDir, "AGENTS.md"));

            var docViolations = new List<string>();
            foreach (string doc in expectedDocs)
            {
                if (!File.Exists(doc))
                    docViolations.Add($"missing required doc: {Rel(repoRoot, doc)}");
            }

            string skillsRoot = Path.Combine(repoRoot, ".agents", "skills");
            string[] skillFiles = Directory.Exists(skillsRoot)
                ? Directory.GetFiles(skillsRoot, "SKILL.md", SearchOption.AllDirectories)
                    .Where(p => string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(p))), "skills", StringComparison.Ordinal))
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<string>();
            TestRunner.Assert(skillFiles.Length >= 4, $"expected >= 4 SKILL.md files under .agents/skills/*/, found {skillFiles.Length}");

            foreach (string sk in skillFiles)
            {
                string raw = File.ReadAllText(sk).Replace("\r\n", "\n", StringComparison.Ordinal);
                Match fm = Regex.Match(raw, @"^---\n([\s\S]*?)\n---\n");
                if (!fm.Success)
                {
                    docViolations.Add($"missing YAML frontmatter: {Rel(repoRoot, sk)}");
                    continue;
                }
                string folder = Path.GetFileName(Path.GetDirectoryName(sk));
                Match nm = Regex.Match(fm.Groups[1].Value, @"^name:\s*(\S+)", RegexOptions.Multiline);
                Match ds = Regex.Match(fm.Groups[1].Value, @"^description:\s*(.+)", RegexOptions.Multiline);
                if (!nm.Success || nm.Groups[1].Value != folder)
                    docViolations.Add($"skill name mismatch in {Rel(repoRoot, sk)} (folder='{folder}')");
                if (!ds.Success || !ds.Groups[1].Value.Trim().StartsWith("Use when", StringComparison.Ordinal))
                    docViolations.Add($"skill description must start with 'Use when' in {Rel(repoRoot, sk)}");
            }

            // Relative markdown link integrity across all tracked agent docs
            var linkFiles = expectedDocs
                .Where(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(p), "llms.txt", StringComparison.Ordinal))
                .Concat(new[] { Path.Combine(repoRoot, "GLOSSARY.md") })
                .Concat(skillFiles)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var linkRegex = new Regex(@"\]\(([^)#\s]+)(?:#[^)]*)?\)", RegexOptions.Compiled);
            foreach (string df in linkFiles)
            {
                if (!File.Exists(df)) continue;
                string stripped = Regex.Replace(File.ReadAllText(df), @"```[\s\S]*?```", string.Empty);
                string baseDir = Path.GetDirectoryName(df);
                foreach (Match lm in linkRegex.Matches(stripped))
                {
                    string target = lm.Groups[1].Value;
                    if (target.Contains("://", StringComparison.Ordinal) ||
                        target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                        target.StartsWith("#", StringComparison.Ordinal))
                        continue;
                    string resolved = Path.GetFullPath(Path.Combine(baseDir, target));
                    if (!File.Exists(resolved) && !Directory.Exists(resolved))
                        docViolations.Add($"broken link in {Rel(repoRoot, df)} -> {target}");
                }
            }

            TestRunner.AssertEqual(0, docViolations.Count,
                $"Doc / skill / link violation(s):\n  {string.Join("\n  ", docViolations)}");
        });

        TestRunner.Run("Invariant 17: Core/Extension depth, declarative shell limits, ExtensionUnit placement, narrow Bind seams, and GLOSSARY.md", () =>
        {
            string repoRoot = TestRepo.Root;
            var violations = new List<string>();

            // Declarative extension shell size limits across all feature modules
            string featuresRoot = Path.Combine(srcRoot, "Features");
            string[] featureDirs = Directory.GetDirectories(featuresRoot)
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            foreach (string feat in featureDirs)
            {
                string sp = Path.Combine(featuresRoot, feat, feat + "Module.cs");
                if (!File.Exists(sp))
                {
                    violations.Add($"missing extension shell: {Rel(srcRoot, sp)}");
                    continue;
                }
                int loc = File.ReadAllLines(sp).Length;
                if (loc > 140)
                    violations.Add($"{Rel(srcRoot, sp)} has {loc} LOC (must be <= 140)");
            }

            // BoscaliMod.cs kernel size limit
            string boscaliModPath = Path.Combine(srcRoot, "Core", "BoscaliMod.cs");
            if (!File.Exists(boscaliModPath))
            {
                violations.Add("missing Core/BoscaliMod.cs");
            }
            else
            {
                int modLoc = File.ReadAllLines(boscaliModPath).Length;
                if (modLoc > 400)
                    violations.Add($"Core/BoscaliMod.cs has {modLoc} LOC (must be <= 400)");
            }

            // GameRefs.cs hub and partial size limits + ValidateStartup()
            string gameDir = Path.Combine(srcRoot, "Core", "Game");
            string gameRefsPath = Path.Combine(gameDir, "GameRefs.cs");
            if (!File.Exists(gameRefsPath))
            {
                violations.Add("missing Core/Game/GameRefs.cs");
            }
            else
            {
                int mainLoc = File.ReadAllLines(gameRefsPath).Length;
                if (mainLoc > 900)
                    violations.Add($"Core/Game/GameRefs.cs has {mainLoc} LOC (must be <= 900)");
                if (!Regex.IsMatch(Clean(gameRefsPath), @"\bvoid\s+ValidateStartup\s*\(\s*\)"))
                    violations.Add("Core/Game/GameRefs.cs must declare ValidateStartup()");
            }
            foreach (string partialPath in Directory.GetFiles(gameDir, "GameRefs.*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
            {
                int partialLoc = File.ReadAllLines(partialPath).Length;
                if (partialLoc > 700)
                    violations.Add($"{Rel(srcRoot, partialPath)} has {partialLoc} LOC (must be <= 700)");
            }

            // MfdStrings*.cs partial size limits
            string uiDir = Path.Combine(srcRoot, "Core", "Ui");
            string[] mfdStringFiles = Directory.GetFiles(uiDir, "MfdStrings*.cs", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            if (mfdStringFiles.Length == 0)
                violations.Add("missing Core/Ui/MfdStrings*.cs");
            foreach (string mf in mfdStringFiles)
            {
                int loc = File.ReadAllLines(mf).Length;
                if (loc > 900)
                    violations.Add($"{Rel(srcRoot, mf)} has {loc} LOC (must be <= 900)");
            }

            // ExtensionUnit placement and canonical namespace
            List<ExtensionUnitInfo> extensionUnits = DiscoverExtensionUnits(srcRoot, allCsFiles);
            TestRunner.Assert(extensionUnits.Count >= 30,
                $"expected >= 30 concrete ExtensionUnit subclasses, discovered {extensionUnits.Count}");
            foreach (ExtensionUnitInfo unit in extensionUnits)
            {
                string[] parts = unit.RelativePath.Split('/');
                if (unit.IsCore)
                {
                    bool validLocation = parts.Length == 3 &&
                        string.Equals(parts[0], "Core", StringComparison.Ordinal) &&
                        string.Equals(parts[1], "Modules", StringComparison.Ordinal);
                    if (!validLocation)
                        violations.Add($"{unit.RelativePath}: Core ExtensionUnit '{unit.ClassName}' must reside directly in src/Core/Modules/");
                    if (!string.Equals(unit.FileNamespace, "BoscaliSummer.Core.Modules", StringComparison.Ordinal))
                        violations.Add($"{unit.RelativePath}: Core ExtensionUnit '{unit.ClassName}' namespace '{unit.FileNamespace}' must be 'BoscaliSummer.Core.Modules'");
                }
                else
                {
                    bool validLocation = parts.Length == 4 &&
                        string.Equals(parts[0], "Features", StringComparison.Ordinal) &&
                        string.Equals(parts[2], "Runtime", StringComparison.Ordinal);
                    if (!validLocation)
                        violations.Add($"{unit.RelativePath}: feature ExtensionUnit '{unit.ClassName}' must reside directly in src/Features/<Mod>/Runtime/");
                    string seg = string.Equals(unit.FeatureName, "Aircraft", StringComparison.Ordinal) ? "Airframes" : unit.FeatureName;
                    string expectedNs = $"BoscaliSummer.Features.{seg}.Runtime";
                    if (!string.Equals(unit.FileNamespace, expectedNs, StringComparison.Ordinal))
                        violations.Add($"{unit.RelativePath}: feature ExtensionUnit '{unit.ClassName}' namespace '{unit.FileNamespace}' must be '{expectedNs}'");
                }
            }

            // 100% StateSlot<T> ModuleContext coverage (BindPort or BindPortLease in src/)
            var stateSlots = new List<StateSlotDecl>();
            string stateDir = Path.Combine(srcRoot, "Core", "State");
            foreach (string sf in Directory.GetFiles(stateDir, "*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                stateSlots.AddRange(FindStateSlotDeclarations(Clean(sf), Rel(srcRoot, sf)));
            TestRunner.Assert(stateSlots.Count >= 47,
                $"expected >= 47 StateSlot<T> declarations in src/Core/State/*.cs, found {stateSlots.Count}");

            var boundSlotRefs = new List<(string Owner, string Slot)>();
            foreach (string file in allCsFiles)
                boundSlotRefs.AddRange(FindBoundStateSlotRefs(Clean(file)));
            violations.AddRange(FindBypassedStateSlots(stateSlots, boundSlotRefs));

            // Explicit ExtensionUnit.DependsOnUnits validity against owning *Module.cs CreateUnits() order
            violations.AddRange(FindExtensionUnitDependencyViolations(srcRoot, extensionUnits));

            // Zero wide positional delegate-bag Bind* methods (> 4 Func/Action/Predicate parameters)
            // across all src/Core/State/*.cs except WarState*.cs legacy shims and HudBus.cs (ingame test lock).
            foreach (string sf in Directory.GetFiles(stateDir, "*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
            {
                string fileName = Path.GetFileName(sf);
                if (string.Equals(fileName, "HudBus.cs", StringComparison.Ordinal) ||
                    string.Equals(fileName, "WarState.cs", StringComparison.Ordinal) ||
                    fileName.StartsWith("WarState.", StringComparison.Ordinal))
                    continue;
                violations.AddRange(FindWideDelegateBagBindMethods(Clean(sf), Rel(srcRoot, sf), maxDelegates: 4));
            }

            // GLOSSARY.md exists at repo root and is linked from AGENTS.md and llms.txt
            string glossaryPath = Path.Combine(repoRoot, "GLOSSARY.md");
            if (!File.Exists(glossaryPath))
                violations.Add("missing GLOSSARY.md at repo root");
            var glossaryLinkRegex = new Regex(@"\]\((?:\./)?GLOSSARY\.md(?:#[^)]*)?\)", RegexOptions.Compiled);
            foreach (string indexDoc in new[] { "AGENTS.md", "llms.txt" })
            {
                string indexPath = Path.Combine(repoRoot, indexDoc);
                if (!File.Exists(indexPath))
                {
                    violations.Add($"missing {indexDoc} at repo root");
                    continue;
                }
                string indexText = Regex.Replace(File.ReadAllText(indexPath), @"```[\s\S]*?```", string.Empty);
                if (!glossaryLinkRegex.IsMatch(indexText))
                    violations.Add($"{indexDoc} must link to GLOSSARY.md");
            }

            TestRunner.AssertEqual(0, violations.Count,
                $"Invariant 17 violation(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.Run("Invariant 18: Deep-module Domain layering, zero leftover [DEBUG-] tags, and scanner negative self-tests", () =>
        {
            // Negative self-tests ("prove the rules bite")
            TestRunner.AssertEqual(1,
                FindDomainToHigherLayerViolations(
                    StripCommentsAndStrings("using BoscaliSummer.Features.Wing.Runtime;\nnamespace BoscaliSummer.Features.Wing.Domain;"),
                    "probe/Domain/Leak1.cs").Count,
                "Domain->Higher scanner catches qualified Runtime using");
            TestRunner.AssertEqual(1,
                FindDomainToHigherLayerViolations(
                    StripCommentsAndStrings("using BoscaliSummer.Features.Aircraft.Presentation;"),
                    "probe/Domain/Leak2.cs").Count,
                "Domain->Higher scanner catches qualified Presentation using");
            TestRunner.AssertEqual(1,
                FindDomainToHigherLayerViolations(
                    StripCommentsAndStrings("var x = Features.Theater.Patches.Foo;"),
                    "probe/Domain/Leak3.cs").Count,
                "Domain->Higher scanner catches relative Patches reference");
            TestRunner.AssertEqual(0,
                FindDomainToHigherLayerViolations(
                    StripCommentsAndStrings("using System.Runtime.CompilerServices;\nusing BoscaliSummer.Features.Wing.Domain;\nusing BoscaliSummer.Core.State;"),
                    "probe/Domain/Clean.cs").Count,
                "Domain->Higher scanner ignores System.Runtime.* and own Domain namespace");

            TestRunner.AssertEqual(1,
                FindDebugTagMarkers("// [DEBUG-a4f2] temporary probe", "probe/Dbg1.cs").Count,
                "DEBUG-tag scanner catches commented tag");
            TestRunner.AssertEqual(1,
                FindDebugTagMarkers("logger.LogInfo(\"[DEBUG-b12c] hit\");", "probe/Dbg2.cs").Count,
                "DEBUG-tag scanner catches string-literal log tag");
            TestRunner.AssertEqual(0,
                FindDebugTagMarkers("// Debug helper\n[Conditional(\"DEBUG\")]\nvoid Log(string msg) {}", "probe/DbgClean.cs").Count,
                "DEBUG-tag scanner ignores Conditional DEBUG and normal comments");

            TestRunner.AssertEqual(1,
                FindWideDelegateBagBindMethods(
                    "internal static void Bind(Func<int> a, Action b, Predicate<int> c, Func<int, int, string> d, Action<bool> e) {}",
                    "probe/WideBind.cs", maxDelegates: 4).Count,
                "Wide-Bind scanner catches 5 delegate parameters (> 4)");
            TestRunner.AssertEqual(0,
                FindWideDelegateBagBindMethods(
                    "internal static void Bind(IMyPort p) {}\ninternal static void BindOk(Func<int> a, Action b, Predicate<int> c, Func<int, int, string> d) {}",
                    "probe/NarrowBind.cs", maxDelegates: 4).Count,
                "Wide-Bind scanner passes typed port Bind and <= 4 delegate parameters");

            // StateSlot coverage scanner negative & positive self-tests
            var probeSlots = FindStateSlotDeclarations(
                StripCommentsAndStrings(
                    "internal static class ProbeState {\n" +
                    "    internal static readonly StateSlot<IFoo> BoundSlot = new StateSlot<IFoo>(\"Probe.Bound\");\n" +
                    "    internal static readonly StateSlot<Func<bool>> LeaseSlot = new StateSlot<Func<bool>>(\"Probe.Lease\");\n" +
                    "    internal static readonly StateSlot<IBar> BypassedSlot = new StateSlot<IBar>(\"Probe.Bypassed\");\n" +
                    "}\n" +
                    "internal sealed class StateSlot<T> where T : class {}"),
                "probe/ProbeState.cs");
            TestRunner.AssertEqual(3, probeSlots.Count, "StateSlot scanner parses nested generics and skips class StateSlot<T>");
            var probeRefs = FindBoundStateSlotRefs(
                StripCommentsAndStrings(
                    "public TPort BindPort<TPort>(StateSlot<TPort> slot, TPort provider) => provider;\n" +
                    "ctx.BindPort(ProbeState.BoundSlot, foo);\n" +
                    "ctx.BindPortLease<Func<bool>>(ProbeState.LeaseSlot);"));
            List<string> bypassedProbe = FindBypassedStateSlots(probeSlots, probeRefs);
            TestRunner.AssertEqual(1, bypassedProbe.Count, "StateSlot scanner catches bypassed slot");
            TestRunner.Assert(bypassedProbe[0].Contains("BypassedSlot", StringComparison.Ordinal), "bypassed report names BypassedSlot");
            var probeRefsAll = FindBoundStateSlotRefs(
                StripCommentsAndStrings(
                    "ctx.BindPort(ProbeState.BoundSlot, foo);\n" +
                    "ctx.BindPortLease<Func<bool>>(ProbeState.LeaseSlot);\n" +
                    "ctx.BindPort(ProbeState.BypassedSlot, bar);"));
            TestRunner.AssertEqual(0, FindBypassedStateSlots(probeSlots, probeRefsAll).Count, "StateSlot scanner passes when all slots are bound");

            // ExtensionUnit.DependsOnUnits scanner negative & positive self-tests
            var pairMeta = new Dictionary<string, (string UnitId, List<string> Deps)>(StringComparer.Ordinal)
            {
                ["UnitA"] = ("unit-a", new List<string>()),
                ["UnitB"] = ("unit-b", new List<string> { "unit-a" }),
            };
            TestRunner.AssertEqual(0,
                ValidateModuleUnitDependencies("probe", new[] { "UnitA", "UnitB" }, pairMeta).Count,
                "DependsOnUnits scanner accepts valid declaration order");
            TestRunner.AssertEqual(1,
                ValidateModuleUnitDependencies("probe", new[] { "UnitB", "UnitA" }, pairMeta).Count,
                "DependsOnUnits scanner rejects inverted declaration order");
            TestRunner.AssertEqual(1,
                ValidateModuleUnitDependencies("probe", new[] { "UnitA" }, pairMeta).Count,
                "DependsOnUnits scanner rejects dependent unit omitted from CreateUnits()");
            TestRunner.AssertEqual(1,
                ValidateModuleUnitDependencies("probe", new[] { "UnitSelf" },
                    new Dictionary<string, (string UnitId, List<string> Deps)>(StringComparer.Ordinal)
                    { ["UnitSelf"] = ("unit-self", new List<string> { "unit-self" }) }).Count,
                "DependsOnUnits scanner rejects self-dependency");
            TestRunner.AssertEqual(1,
                ValidateModuleUnitDependencies("probe", new[] { "UnitUnknown" },
                    new Dictionary<string, (string UnitId, List<string> Deps)>(StringComparer.Ordinal)
                    { ["UnitUnknown"] = ("unit-unknown", new List<string> { "missing-id" }) }).Count,
                "DependsOnUnits scanner rejects unknown dependency");
            TestRunner.AssertEqual(1,
                ValidateModuleUnitDependencies("probe", new[] { "UnitEmpty" },
                    new Dictionary<string, (string UnitId, List<string> Deps)>(StringComparer.Ordinal)
                    { ["UnitEmpty"] = ("unit-empty", new List<string> { string.Empty }) }).Count,
                "DependsOnUnits scanner rejects empty dependency");

            var domainViolations = new List<string>();
            var debugTagViolations = new List<string>();
            foreach (string file in allCsFiles)
            {
                string rel = Rel(srcRoot, file);
                string[] parts = rel.Split('/');
                if (parts.Length == 4 &&
                    string.Equals(parts[0], "Features", StringComparison.Ordinal) &&
                    string.Equals(parts[2], "Domain", StringComparison.Ordinal))
                {
                    domainViolations.AddRange(FindDomainToHigherLayerViolations(Clean(file), rel));
                }

                debugTagViolations.AddRange(FindDebugTagMarkers(File.ReadAllText(file), rel));
            }

            TestRunner.AssertEqual(0, domainViolations.Count,
                $"Domain -> Higher layer reference(s) found:\n  {string.Join("\n  ", domainViolations)}");
            TestRunner.AssertEqual(0, debugTagViolations.Count,
                $"Leftover [DEBUG- marker(s) found in src/:\n  {string.Join("\n  ", debugTagViolations)}");
        });

        TestRunner.Run("Invariant 19: Doc-to-code integrity — pure GLOSSARY.md with bold cross-references and live backticked src/ paths", () =>
        {
            string repoRoot = TestRepo.Root;
            var violations = new List<string>();

            // GLOSSARY.md must stay pure domain vocabulary with bold cross-references.
            string glossaryPath = Path.Combine(repoRoot, "GLOSSARY.md");
            if (!File.Exists(glossaryPath))
            {
                violations.Add("missing GLOSSARY.md at repo root");
            }
            else
            {
                string glossaryRaw = File.ReadAllText(glossaryPath);
                foreach (Match m in Regex.Matches(glossaryRaw, @"\bsrc/[^\s`)]*"))
                    violations.Add($"GLOSSARY.md:{CountLinesUpTo(glossaryRaw, m.Index)}: contains src/ path '{m.Value}'");
                foreach (Match m in Regex.Matches(glossaryRaw, @"\b[A-Za-z0-9_.*-]+\.cs\b"))
                    violations.Add($"GLOSSARY.md:{CountLinesUpTo(glossaryRaw, m.Index)}: contains .cs filename '{m.Value}'");
                if (!Regex.IsMatch(glossaryRaw, @"\*\*[^*\r\n]+\*\*"))
                    violations.Add("GLOSSARY.md must contain bold cross-references (**...**)");
            }

            // Every non-template backticked src/... path in tracked agent docs must exist on disk.
            string skillsRoot = Path.Combine(repoRoot, ".agents", "skills");
            var docFiles = new List<string>
            {
                Path.Combine(repoRoot, "AGENTS.md"),
                Path.Combine(repoRoot, "llms.txt"),
            };
            docFiles.AddRange(Directory.GetFiles(srcRoot, "AGENTS.md", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal));
            if (Directory.Exists(skillsRoot))
            {
                docFiles.AddRange(Directory.GetFiles(skillsRoot, "SKILL.md", SearchOption.AllDirectories)
                    .Where(p => string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(p))), "skills", StringComparison.Ordinal))
                    .OrderBy(p => p, StringComparer.Ordinal));
            }

            int checkedPaths = 0;
            var backtickSrcRegex = new Regex(@"`(src/[^`\s]+)`", RegexOptions.Compiled);
            foreach (string doc in docFiles.Distinct(StringComparer.Ordinal))
            {
                if (!File.Exists(doc)) continue;
                string stripped = Regex.Replace(File.ReadAllText(doc), @"```[\s\S]*?```", string.Empty);
                foreach (Match m in backtickSrcRegex.Matches(stripped))
                {
                    string rawToken = m.Groups[1].Value;
                    if (IsTemplateOrGlobPath(rawToken)) continue;
                    string candidate = rawToken.Split(':')[0].Split('#')[0].TrimEnd('.', ',', ';', ')');
                    if (!candidate.StartsWith("src/", StringComparison.Ordinal)) continue;
                    checkedPaths++;
                    string full = Path.GetFullPath(Path.Combine(repoRoot, candidate));
                    if (!File.Exists(full) && !Directory.Exists(full))
                        violations.Add($"{Rel(repoRoot, doc)}: missing backticked path '{rawToken}'");
                }
            }

            TestRunner.Assert(checkedPaths >= 10, $"expected >= 10 concrete backticked src/ paths checked, saw {checkedPaths}");
            TestRunner.AssertEqual(0, violations.Count,
                $"Invariant 19 doc-to-code violation(s):\n  {string.Join("\n  ", violations)}");
        });

        TestRunner.EndSuite();
    }

    private static string StripCommentsPreservingStrings(string txt)
    {
        var sb = new StringBuilder(txt.Length);
        int i = 0;
        int n = txt.Length;
        while (i < n)
        {
            char c = txt[i];
            if (c == '/' && i + 1 < n && txt[i + 1] == '/')
            {
                while (i < n && txt[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && txt[i + 1] == '*')
            {
                i += 2;
                while (i < n && !(txt[i] == '*' && i + 1 < n && txt[i + 1] == '/'))
                {
                    if (txt[i] == '\n') sb.Append('\n');
                    i++;
                }
                i += 2;
                continue;
            }
            if (c == '@' && i + 1 < n && txt[i + 1] == '"')
            {
                sb.Append("@\"");
                i += 2;
                while (i < n)
                {
                    if (txt[i] == '"')
                    {
                        if (i + 1 < n && txt[i + 1] == '"') { sb.Append("\"\""); i += 2; continue; }
                        sb.Append('"');
                        i++;
                        break;
                    }
                    sb.Append(txt[i]);
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(quote);
                i++;
                while (i < n)
                {
                    if (txt[i] == '\\' && i + 1 < n)
                    {
                        sb.Append(txt[i]).Append(txt[i + 1]);
                        i += 2;
                        continue;
                    }
                    sb.Append(txt[i]);
                    if (txt[i] == quote) { i++; break; }
                    i++;
                }
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string VerifyLexicalAndDelimiterBalance(string txt)
    {
        var stack = new Stack<(char Open, int Line)>();
        int line = 1;
        int i = 0;
        int n = txt.Length;

        while (i < n)
        {
            char c = txt[i];
            if (c == '\n')
            {
                line++;
                i++;
                continue;
            }
            if (c == '/' && i + 1 < n && txt[i + 1] == '/')
            {
                while (i < n && txt[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && txt[i + 1] == '*')
            {
                int startLine = line;
                i += 2;
                bool closed = false;
                while (i < n)
                {
                    if (txt[i] == '\n') line++;
                    if (txt[i] == '*' && i + 1 < n && txt[i + 1] == '/')
                    {
                        i += 2;
                        closed = true;
                        break;
                    }
                    i++;
                }
                if (!closed) return $"unclosed block comment starting at line {startLine}";
                continue;
            }
            if ((c == '@' && i + 1 < n && txt[i + 1] == '"') ||
                (c == '$' && i + 2 < n && txt[i + 1] == '@' && txt[i + 2] == '"') ||
                (c == '@' && i + 2 < n && txt[i + 1] == '$' && txt[i + 2] == '"'))
            {
                int startLine = line;
                i += (c == '@' && txt[i + 1] == '"') ? 2 : 3;
                bool closed = false;
                while (i < n)
                {
                    if (txt[i] == '\n') line++;
                    if (txt[i] == '"')
                    {
                        if (i + 1 < n && txt[i + 1] == '"') { i += 2; continue; }
                        i++;
                        closed = true;
                        break;
                    }
                    i++;
                }
                if (!closed) return $"unclosed verbatim string starting at line {startLine}";
                continue;
            }
            if (c == '$' && i + 1 < n && txt[i + 1] == '"')
            {
                // Interpolated single-line string: scan carefully with nested { ... } expressions
                int startLine = line;
                i += 2;
                int interpBraces = 0;
                bool closed = false;
                while (i < n)
                {
                    char sc = txt[i];
                    if (sc == '\n' && interpBraces == 0)
                        return $"unclosed interpolated string at line {startLine}";
                    if (sc == '\n') line++;
                    if (sc == '\\' && interpBraces == 0 && i + 1 < n) { i += 2; continue; }
                    if (sc == '{')
                    {
                        if (interpBraces == 0 && i + 1 < n && txt[i + 1] == '{') { i += 2; continue; }
                        interpBraces++;
                        i++;
                        continue;
                    }
                    if (sc == '}' && interpBraces > 0)
                    {
                        interpBraces--;
                        i++;
                        continue;
                    }
                    if (sc == '"' && interpBraces == 0)
                    {
                        i++;
                        closed = true;
                        break;
                    }
                    if (sc == '"' && interpBraces > 0)
                    {
                        // Inner string literal inside interpolation hole
                        i++;
                        while (i < n && txt[i] != '"')
                        {
                            if (txt[i] == '\\' && i + 1 < n) { i += 2; continue; }
                            if (txt[i] == '\n') line++;
                            i++;
                        }
                        if (i < n) i++;
                        continue;
                    }
                    i++;
                }
                if (!closed) return $"unclosed interpolated string starting at line {startLine}";
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                int startLine = line;
                i++;
                bool closed = false;
                while (i < n)
                {
                    if (txt[i] == '\\' && i + 1 < n) { i += 2; continue; }
                    if (txt[i] == '\n') return $"unclosed {(quote == '"' ? "string" : "char")} literal at line {startLine}";
                    if (txt[i] == quote) { i++; closed = true; break; }
                    i++;
                }
                if (!closed) return $"unclosed {(quote == '"' ? "string" : "char")} literal at line {startLine}";
                continue;
            }

            if (c == '{' || c == '(' || c == '[')
            {
                stack.Push((c, line));
            }
            else if (c == '}' || c == ')' || c == ']')
            {
                char expectedOpen = c == '}' ? '{' : c == ')' ? '(' : '[';
                if (stack.Count == 0)
                    return $"unmatched closing '{c}' at line {line}";
                var (open, openLine) = stack.Pop();
                if (open != expectedOpen)
                    return $"mismatched '{c}' at line {line} (opened '{open}' at line {openLine})";
            }
            i++;
        }

        if (stack.Count > 0)
        {
            var (open, openLine) = stack.Peek();
            return $"unclosed '{open}' opened at line {openLine}";
        }
        return null;
    }

    private static bool TryVerifyWithRoslynCSharp12(string srcRoot, string[] allCsFiles, out List<string> errors)
    {
        errors = new List<string>();
        string roslynDir = FindSdkRoslynBincore();
        if (roslynDir == null) return false;

        string caPath = Path.Combine(roslynDir, "Microsoft.CodeAnalysis.dll");
        string csPath = Path.Combine(roslynDir, "Microsoft.CodeAnalysis.CSharp.dll");
        if (!File.Exists(caPath) || !File.Exists(csPath)) return false;

        System.Reflection.Assembly caAsm = System.Reflection.Assembly.LoadFrom(caPath);
        System.Reflection.Assembly csAsm = System.Reflection.Assembly.LoadFrom(csPath);

        Type langVerType = csAsm.GetType("Microsoft.CodeAnalysis.CSharp.LanguageVersion", throwOnError: true);
        Type parseOptsType = csAsm.GetType("Microsoft.CodeAnalysis.CSharp.CSharpParseOptions", throwOnError: true);
        Type syntaxTreeType = csAsm.GetType("Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree", throwOnError: true);
        Type severityType = caAsm.GetType("Microsoft.CodeAnalysis.DiagnosticSeverity", throwOnError: true);
        Type diagnosticType = caAsm.GetType("Microsoft.CodeAnalysis.Diagnostic", throwOnError: true);

        object csharp12 = Enum.Parse(langVerType, "CSharp12");
        object errorSeverity = Enum.Parse(severityType, "Error");
        object parseOpts = parseOptsType.GetProperty("Default")!.GetValue(null)!;
        parseOpts = parseOptsType.GetMethod("WithLanguageVersion")!.Invoke(parseOpts, new[] { csharp12 })!;

        var parseTextMethod = syntaxTreeType
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .First(m => m.Name == "ParseText" &&
                        m.GetParameters().Length >= 2 &&
                        m.GetParameters()[0].ParameterType == typeof(string) &&
                        m.GetParameters()[1].ParameterType == parseOptsType);
        var parameters = parseTextMethod.GetParameters();
        int paramCount = parameters.Length;
        object[] defaultTail = new object[paramCount];
        for (int p = 3; p < paramCount; p++)
        {
            object dv = parameters[p].DefaultValue;
            if ((dv == null || dv is DBNull) && parameters[p].ParameterType.IsValueType)
                dv = Activator.CreateInstance(parameters[p].ParameterType);
            defaultTail[p] = dv;
        }

        var getDiagnosticsMethod = caAsm.GetType("Microsoft.CodeAnalysis.SyntaxTree", throwOnError: true)
            .GetMethod("GetDiagnostics", new[] { typeof(System.Threading.CancellationToken) });
        if (getDiagnosticsMethod == null) return false;
        object[] diagArgs = { default(System.Threading.CancellationToken) };
        var severityProp = diagnosticType.GetProperty("Severity");
        if (severityProp == null) return false;

        var bag = new ConcurrentBag<string>();
        Parallel.ForEach(allCsFiles, file =>
        {
            string raw = File.ReadAllText(file);
            object[] args = new object[paramCount];
            args[0] = raw;
            args[1] = parseOpts;
            if (paramCount > 2) args[2] = file;
            for (int p = 3; p < paramCount; p++)
                args[p] = defaultTail[p];

            object tree = parseTextMethod.Invoke(null, args);
            if (tree == null) return;
            var diags = (System.Collections.IEnumerable)getDiagnosticsMethod.Invoke(tree, diagArgs);
            if (diags == null) return;
            foreach (object d in diags)
            {
                if (d != null && Equals(severityProp.GetValue(d), errorSeverity))
                    bag.Add($"{Rel(srcRoot, file)}: {d}");
            }
        });

        errors.AddRange(bag.OrderBy(s => s, StringComparer.Ordinal));
        return true;
    }

    private static string FindSdkRoslynBincore()
    {
        var roots = new List<string>();
        string envRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(envRoot)) roots.Add(envRoot);

        string coreLibDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (!string.IsNullOrEmpty(coreLibDir))
        {
            // shared/Microsoft.NETCore.App/<ver> -> ../../.. -> dotnet root
            DirectoryInfo d = new DirectoryInfo(coreLibDir);
            if (d.Parent?.Parent?.Parent != null)
                roots.Add(d.Parent.Parent.Parent.FullName);
        }

        int runtimeMajor = Environment.Version.Major;
        foreach (string root in roots)
        {
            string sdkRoot = Path.Combine(root, "sdk");
            if (!Directory.Exists(sdkRoot)) continue;
            foreach (string sdkDir in Directory.GetDirectories(sdkRoot).OrderByDescending(p => p, StringComparer.Ordinal))
            {
                string folderName = Path.GetFileName(sdkDir);
                int dot = folderName.IndexOf('.');
                if (dot > 0 && int.TryParse(folderName.Substring(0, dot), out int sdkMajor) && sdkMajor > runtimeMajor)
                    continue;

                string bincore = Path.Combine(sdkDir, "Roslyn", "bincore");
                if (File.Exists(Path.Combine(bincore, "Microsoft.CodeAnalysis.CSharp.dll")))
                    return bincore;
            }
        }
        return null;
    }

    private static bool HasShortcutTrigger(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 20) return false;
        int semi = text.IndexOf(';');
        if (semi > 4 && text.Length - semi - 1 >= 8)
            return true;
        return Regex.IsMatch(text, @"\b(if|when|until|before|once|upgrade)\b", RegexOptions.IgnoreCase)
            && (text.Contains(',') || text.Contains(';'));
    }

    private static bool IsUnderDirectory(string path, string directory)
    {
        string fullPath = Path.GetFullPath(path);
        string fullDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(fullDir, StringComparison.Ordinal);
    }

    private static bool IsUiPresentationFile(string srcRoot, string file)
    {
        string rel = Rel(srcRoot, file);
        if (rel.StartsWith("Core/Ui/", StringComparison.Ordinal))
            return true;
        if (!rel.StartsWith("Features/", StringComparison.Ordinal))
            return false;
        int slash = rel.IndexOf('/', "Features/".Length);
        if (slash < 0) return false;
        return rel.Substring(slash + 1).StartsWith("Presentation/", StringComparison.Ordinal);
    }

    // src/FeatureRegistry.cs composes the mod, so it says how many extensions there are.
    private static int ComposedExtensions(string srcRoot) =>
        Regex.Matches(Clean(Path.Combine(srcRoot, "FeatureRegistry.cs")), @"\bnew\s+Features\.\w+\.\w+Module\(\)").Count;

    private static string Rel(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private static readonly ConcurrentDictionary<string, string> CleanSources = new();

    /// <summary>A source file without its comments and strings, read and cleaned once for all rules.</summary>
    private static string Clean(string file) => CleanSources.GetOrAdd(file, f => StripCommentsAndStrings(File.ReadAllText(f)));

    private static string StripCommentsAndStrings(string txt)
    {
        var sb = new StringBuilder(txt.Length);
        int i = 0;
        int n = txt.Length;
        while (i < n)
        {
            char c = txt[i];
            if (c == '/' && i + 1 < n && txt[i + 1] == '/')
            {
                while (i < n && txt[i] != '\n')
                {
                    sb.Append(' ');
                    i++;
                }
            }
            else if (c == '/' && i + 1 < n && txt[i + 1] == '*')
            {
                sb.Append("  ");
                i += 2;
                while (i < n && !(txt[i] == '*' && i + 1 < n && txt[i + 1] == '/'))
                {
                    sb.Append(txt[i] == '\n' ? '\n' : ' ');
                    i++;
                }
                if (i + 1 < n)
                {
                    sb.Append("  ");
                    i += 2;
                }
            }
            else if ((c == '@' && i + 1 < n && txt[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && txt[i + 1] == '@' && txt[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && txt[i + 1] == '$' && txt[i + 2] == '"'))
            {
                int skip = c == '@' && txt[i + 1] == '"' ? 2 : 3;
                for (int k = 0; k < skip; k++) sb.Append(' ');
                i += skip;
                while (i < n)
                {
                    if (txt[i] == '"')
                    {
                        if (i + 1 < n && txt[i + 1] == '"')
                        {
                            sb.Append("  ");
                            i += 2;
                            continue;
                        }
                        sb.Append(' ');
                        i++;
                        break;
                    }
                    sb.Append(txt[i] == '\n' ? '\n' : ' ');
                    i++;
                }
            }
            else if (c == '"')
            {
                sb.Append('"');
                i++;
                while (i < n)
                {
                    if (txt[i] == '\\' && i + 1 < n)
                    {
                        sb.Append("  ");
                        i += 2;
                        continue;
                    }
                    if (txt[i] == '"')
                    {
                        sb.Append('"');
                        i++;
                        break;
                    }
                    sb.Append(txt[i] == '\n' ? '\n' : ' ');
                    i++;
                }
            }
            else if (c == '\'')
            {
                sb.Append('\'');
                i++;
                while (i < n)
                {
                    if (txt[i] == '\\' && i + 1 < n)
                    {
                        sb.Append("  ");
                        i += 2;
                        continue;
                    }
                    if (txt[i] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                        break;
                    }
                    sb.Append(txt[i] == '\n' ? '\n' : ' ');
                    i++;
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static List<ParsedPatchClass> ExtractHarmonyPatchClasses(string clean, string relPath)
    {
        var list = new List<ParsedPatchClass>();
        string fileNs = null;
        Match fileNsMatch = Regex.Match(clean, @"(?m)^\s*namespace\s+([A-Za-z0-9_.]+)\s*;");
        if (fileNsMatch.Success)
            fileNs = fileNsMatch.Groups[1].Value;

        int paren = 0;
        int bracket = 0;
        int stmtStart = 0;
        var stack = new Stack<(string Kind, string Name)>();

        for (int i = 0; i < clean.Length; i++)
        {
            char ch = clean[i];
            if (ch == '(') paren++;
            else if (ch == ')') paren = Math.Max(0, paren - 1);
            else if (ch == '[' && paren == 0) bracket++;
            else if (ch == ']' && paren == 0) bracket = Math.Max(0, bracket - 1);
            else if (ch == ';' && paren == 0 && bracket == 0)
            {
                stmtStart = i + 1;
            }
            else if (ch == '{' && paren == 0 && bracket == 0)
            {
                string header = clean.Substring(stmtStart, i - stmtStart);
                Match nsMatch = Regex.Match(header.Trim(), @"\bnamespace\s+([A-Za-z0-9_.]+)\s*$");
                Match clsMatch = Regex.Match(header, @"\b(?:class|struct)\s+([A-Za-z0-9_]+)\b");
                if (nsMatch.Success)
                {
                    stack.Push(("ns", nsMatch.Groups[1].Value));
                }
                else if (clsMatch.Success)
                {
                    string cls = clsMatch.Groups[1].Value;
                    var parts = new List<string>();
                    if (fileNs != null) parts.Add(fileNs);
                    var stacked = stack.ToArray();
                    for (int k = stacked.Length - 1; k >= 0; k--)
                    {
                        if (stacked[k].Name != null)
                            parts.Add(stacked[k].Name);
                    }
                    parts.Add(cls);
                    if (header.Contains("[HarmonyPatch", StringComparison.Ordinal))
                    {
                        bool isAbs = Regex.IsMatch(header, @"\babstract\b");
                        list.Add(new ParsedPatchClass
                        {
                            FullName = string.Join(".", parts),
                            RelativePath = relPath,
                            IsAbstract = isAbs,
                        });
                    }
                    stack.Push(("cls", cls));
                }
                else
                {
                    stack.Push(("blk", null));
                }
                stmtStart = i + 1;
            }
            else if (ch == '}' && paren == 0 && bracket == 0)
            {
                if (stack.Count > 0) stack.Pop();
                stmtStart = i + 1;
            }
        }
        return list;
    }

    private static readonly Regex ExtensionUnitDeclRegex = new(
        @"\b((?:(?:internal|public|private|protected|sealed|abstract|partial)\s+)*)class\s+([A-Za-z0-9_]+)\s*:\s*(?:[A-Za-z0-9_.]+\.)?ExtensionUnit\b",
        RegexOptions.Compiled);

    private static readonly Regex BindMethodDeclRegex = new(
        @"\b(?:public|internal|private|protected)\s+static\s+[A-Za-z0-9_<>.]+\s+(Bind[A-Za-z0-9_]*)(?:\s*<[^>]+>)?\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex DelegateParamTypeRegex = new(
        @"\b(?:System\.)?(?:Func|Action|Predicate)(?:\s*<|\s+[A-Za-z_])",
        RegexOptions.Compiled);

    private static readonly Regex DomainToHigherLayerRegex = new(
        @"(?:\bBoscaliSummer\.Features|(?<![A-Za-z0-9_.])Features)\.[A-Za-z0-9_]+\.(?:Runtime|Presentation|Patches|Visuals)\b",
        RegexOptions.Compiled);

    private static readonly Regex DebugTagMarkerRegex = new(
        @"\[DEBUG-[A-Za-z0-9_]*",
        RegexOptions.Compiled);

    private static List<string> FindDomainToHigherLayerViolations(string clean, string rel)
    {
        var violations = new List<string>();
        foreach (Match m in DomainToHigherLayerRegex.Matches(clean))
            violations.Add($"{rel}:{CountLinesUpTo(clean, m.Index)}: {m.Value}");
        return violations;
    }

    private static List<string> FindDebugTagMarkers(string raw, string rel)
    {
        var violations = new List<string>();
        foreach (Match m in DebugTagMarkerRegex.Matches(raw))
            violations.Add($"{rel}:{CountLinesUpTo(raw, m.Index)}: {m.Value}");
        return violations;
    }

    private static bool IsTemplateOrGlobPath(string token) =>
        token.IndexOfAny(new[] { '<', '>', '*', '{', '}', '?', '[', ']', '$', '|' }) >= 0 ||
        token.Contains("...", StringComparison.Ordinal);

    private sealed class StateSlotDecl
    {
        public string OwnerType;
        public string SlotName;
        public string RelativePath;
        public int Line;
    }

    private static readonly Regex StateSlotTokenRegex = new(@"\bStateSlot\s*<", RegexOptions.Compiled);
    private static readonly Regex BindPortTokenRegex = new(@"\bBindPort(?:Lease)?\b", RegexOptions.Compiled);
    private static readonly Regex QualifiedIdentRegex = new(@"^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled);
    private static readonly Regex CreateUnitsRegex = new(@"\bCreateUnits\s*\(\s*\)", RegexOptions.Compiled);
    private static readonly Regex NewObjectCtorRegex = new(@"\bnew\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled);
    private static readonly Regex UnitIdMemberRegex = new(@"\boverride\s+string\s+UnitId\b", RegexOptions.Compiled);
    private static readonly Regex DependsOnUnitsMemberRegex = new(@"\boverride\s+string\s*\[\s*\]\s+DependsOnUnits\b", RegexOptions.Compiled);
    private static readonly Regex StringLiteralRegex = new(@"@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""", RegexOptions.Compiled);

    private static int FindMatchingAngle(string s, int openIdx)
    {
        int depth = 0;
        for (int i = openIdx; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch == '<') depth++;
            else if (ch == '>')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static string FindEnclosingClassName(string clean, int targetIndex)
    {
        var stack = new Stack<(string Kind, string Name)>();
        int paren = 0;
        int stmtStart = 0;
        for (int i = 0; i < targetIndex && i < clean.Length; i++)
        {
            char ch = clean[i];
            if (ch == '(') paren++;
            else if (ch == ')') paren = Math.Max(0, paren - 1);
            else if (ch == ';' && paren == 0) stmtStart = i + 1;
            else if (ch == '{' && paren == 0)
            {
                string header = clean.Substring(stmtStart, i - stmtStart);
                Match clsMatch = Regex.Match(header, @"\b(?:class|struct)\s+([A-Za-z_][A-Za-z0-9_]*)\b");
                if (clsMatch.Success)
                    stack.Push(("cls", clsMatch.Groups[1].Value));
                else
                    stack.Push(("blk", null));
                stmtStart = i + 1;
            }
            else if (ch == '}' && paren == 0)
            {
                if (stack.Count > 0) stack.Pop();
                stmtStart = i + 1;
            }
        }
        foreach (var entry in stack)
        {
            if (entry.Kind == "cls" && entry.Name != null)
                return entry.Name;
        }
        return string.Empty;
    }

    private static List<StateSlotDecl> FindStateSlotDeclarations(string clean, string rel)
    {
        var list = new List<StateSlotDecl>();
        foreach (Match m in StateSlotTokenRegex.Matches(clean))
        {
            int openAngle = clean.IndexOf('<', m.Index);
            if (openAngle < 0) continue;
            int closeAngle = FindMatchingAngle(clean, openAngle);
            if (closeAngle < 0) continue;

            int pos = closeAngle + 1;
            SkipWhitespace(clean, ref pos);
            int nameStart = pos;
            while (pos < clean.Length && (char.IsLetterOrDigit(clean[pos]) || clean[pos] == '_')) pos++;
            if (pos == nameStart) continue;
            string slotName = clean.Substring(nameStart, pos - nameStart);
            SkipWhitespace(clean, ref pos);
            if (pos >= clean.Length || clean[pos] != '=') continue;

            list.Add(new StateSlotDecl
            {
                OwnerType = FindEnclosingClassName(clean, m.Index),
                SlotName = slotName,
                RelativePath = rel,
                Line = CountLinesUpTo(clean, m.Index),
            });
        }
        return list;
    }

    private static List<(string Owner, string Slot)> FindBoundStateSlotRefs(string clean)
    {
        var refs = new List<(string Owner, string Slot)>();
        foreach (Match m in BindPortTokenRegex.Matches(clean))
        {
            int pos = m.Index + m.Length;
            SkipWhitespace(clean, ref pos);
            if (pos < clean.Length && clean[pos] == '<')
            {
                int closeAngle = FindMatchingAngle(clean, pos);
                if (closeAngle < 0) continue;
                pos = closeAngle + 1;
                SkipWhitespace(clean, ref pos);
            }
            if (pos >= clean.Length || clean[pos] != '(') continue;

            int argStart = pos + 1;
            int paren = 0;
            int angle = 0;
            int argEnd = -1;
            for (int i = argStart; i < clean.Length; i++)
            {
                char ch = clean[i];
                if (ch == '(') paren++;
                else if (ch == ')')
                {
                    if (paren == 0 && angle == 0) { argEnd = i; break; }
                    paren = Math.Max(0, paren - 1);
                }
                else if (ch == '<') angle++;
                else if (ch == '>') angle = Math.Max(0, angle - 1);
                else if (ch == ',' && paren == 0 && angle == 0) { argEnd = i; break; }
            }
            if (argEnd <= argStart) continue;

            string firstArg = clean.Substring(argStart, argEnd - argStart).Trim();
            if (!QualifiedIdentRegex.IsMatch(firstArg)) continue;
            string[] parts = firstArg.Split('.');
            if (parts.Length >= 2)
                refs.Add((parts[parts.Length - 2], parts[parts.Length - 1]));
            else
                refs.Add((null, parts[0]));
        }
        return refs;
    }

    private static List<string> FindBypassedStateSlots(
        IReadOnlyList<StateSlotDecl> declarations,
        IReadOnlyList<(string Owner, string Slot)> boundRefs)
    {
        var qualified = new HashSet<string>(StringComparer.Ordinal);
        var unqualified = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < boundRefs.Count; i++)
        {
            var r = boundRefs[i];
            if (string.IsNullOrEmpty(r.Owner))
                unqualified.Add(r.Slot);
            else
                qualified.Add(r.Owner + "." + r.Slot);
        }

        var violations = new List<string>();
        for (int i = 0; i < declarations.Count; i++)
        {
            StateSlotDecl d = declarations[i];
            bool covered = unqualified.Contains(d.SlotName) ||
                (!string.IsNullOrEmpty(d.OwnerType) && qualified.Contains(d.OwnerType + "." + d.SlotName));
            if (!covered)
                violations.Add($"{d.RelativePath}:{d.Line}: StateSlot '{d.OwnerType}.{d.SlotName}' is not bound via ModuleContext.BindPort or BindPortLease");
        }
        return violations;
    }

    private static List<string> FindExtensionUnitDependencyViolations(string srcRoot, List<ExtensionUnitInfo> extensionUnits)
    {
        var violations = new List<string>();
        var unitsByFeature = new Dictionary<string, List<ExtensionUnitInfo>>(StringComparer.Ordinal);
        foreach (ExtensionUnitInfo unit in extensionUnits)
        {
            if (unit.IsCore)
            {
                string coreText = StripCommentsPreservingStrings(File.ReadAllText(unit.FullPath));
                string coreBody = ExtractClassBody(coreText, unit.ClassName);
                var (_, coreDeps) = ExtractUnitIdAndDeps(coreBody, unit.ClassName);
                if (coreDeps.Count > 0)
                    violations.Add($"{unit.RelativePath}: Core ExtensionUnit '{unit.ClassName}' declares DependsOnUnits without a feature CreateUnits() manifest");
                continue;
            }
            if (string.IsNullOrEmpty(unit.FeatureName)) continue;
            if (!unitsByFeature.TryGetValue(unit.FeatureName, out var list))
            {
                list = new List<ExtensionUnitInfo>();
                unitsByFeature[unit.FeatureName] = list;
            }
            list.Add(unit);
        }

        foreach (var kv in unitsByFeature.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            string featureName = kv.Key;
            string modulePath = Path.Combine(srcRoot, "Features", featureName, featureName + "Module.cs");
            if (!File.Exists(modulePath)) continue;

            string modText = StripCommentsPreservingStrings(File.ReadAllText(modulePath));
            List<string> createOrder = ExtractCreateUnitsOrder(modText);
            var unitMeta = new Dictionary<string, (string UnitId, List<string> Deps)>(StringComparer.Ordinal);
            foreach (ExtensionUnitInfo unit in kv.Value)
            {
                string unitText = StripCommentsPreservingStrings(File.ReadAllText(unit.FullPath));
                string unitBody = ExtractClassBody(unitText, unit.ClassName);
                unitMeta[unit.ClassName] = ExtractUnitIdAndDeps(unitBody, unit.ClassName);
            }

            violations.AddRange(ValidateModuleUnitDependencies(featureName, createOrder, unitMeta));
        }

        return violations;
    }

    private static List<string> ValidateModuleUnitDependencies(
        string moduleLabel,
        IReadOnlyList<string> createUnitsOrder,
        IReadOnlyDictionary<string, (string UnitId, List<string> Deps)> unitMeta)
    {
        var violations = new List<string>();
        var idToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < createUnitsOrder.Count; i++)
        {
            string cls = createUnitsOrder[i];
            if (unitMeta.TryGetValue(cls, out var meta) && !idToIndex.ContainsKey(meta.UnitId))
                idToIndex[meta.UnitId] = i;
        }

        for (int i = 0; i < createUnitsOrder.Count; i++)
        {
            string cls = createUnitsOrder[i];
            if (!unitMeta.TryGetValue(cls, out var meta) || meta.Deps.Count == 0) continue;
            for (int d = 0; d < meta.Deps.Count; d++)
            {
                string depId = meta.Deps[d];
                if (string.IsNullOrEmpty(depId))
                    violations.Add($"{moduleLabel}/{cls}: DependsOnUnits contains a null or empty entry");
                else if (!idToIndex.TryGetValue(depId, out int depIdx))
                    violations.Add($"{moduleLabel}/{cls}: DependsOnUnits entry '{depId}' does not match any UnitId in CreateUnits()");
                else if (depIdx >= i)
                    violations.Add($"{moduleLabel}/{cls}: DependsOnUnits entry '{depId}' (index {depIdx}) must appear earlier than '{meta.UnitId}' (index {i}) in CreateUnits()");
            }
        }

        // Catch units declaring DependsOnUnits that are omitted from CreateUnits()
        foreach (var kv in unitMeta)
        {
            if (kv.Value.Deps.Count > 0 && !createUnitsOrder.Contains(kv.Key))
                violations.Add($"{moduleLabel}/{kv.Key}: declares DependsOnUnits but is not instantiated in CreateUnits()");
        }
        return violations;
    }

    private static List<string> ExtractCreateUnitsOrder(string textWithStrings)
    {
        var order = new List<string>();
        Match m = CreateUnitsRegex.Match(textWithStrings);
        if (!m.Success) return order;
        string body = ExtractMemberBody(textWithStrings, m.Index + m.Length);
        if (string.IsNullOrEmpty(body)) return order;
        foreach (Match cm in NewObjectCtorRegex.Matches(body))
            order.Add(cm.Groups[1].Value);
        return order;
    }

    private static string ExtractClassBody(string textWithStrings, string className)
    {
        var rx = new Regex(@"\bclass\s+" + Regex.Escape(className) + @"\b");
        Match m = rx.Match(textWithStrings);
        if (!m.Success) return string.Empty;
        int brace = IndexOfOutsideStrings(textWithStrings, m.Index + m.Length, '{');
        if (brace < 0) return string.Empty;
        int close = FindMatchingBraceRespectingStrings(textWithStrings, brace);
        return close > brace ? textWithStrings.Substring(brace + 1, close - brace - 1) : string.Empty;
    }

    private static (string UnitId, List<string> Deps) ExtractUnitIdAndDeps(string classBody, string defaultUnitId)
    {
        string unitId = defaultUnitId;
        var deps = new List<string>();
        if (string.IsNullOrEmpty(classBody)) return (unitId, deps);

        Match idMatch = UnitIdMemberRegex.Match(classBody);
        if (idMatch.Success)
        {
            string idBody = ExtractMemberBody(classBody, idMatch.Index + idMatch.Length);
            List<string> idLits = ExtractStringLiterals(idBody);
            if (idLits.Count > 0) unitId = idLits[0];
        }

        Match depsMatch = DependsOnUnitsMemberRegex.Match(classBody);
        if (depsMatch.Success)
        {
            string depsBody = ExtractMemberBody(classBody, depsMatch.Index + depsMatch.Length);
            deps.AddRange(ExtractStringLiterals(depsBody));
        }

        return (unitId, deps);
    }

    private static string ExtractMemberBody(string textWithStrings, int startIdx)
    {
        int pos = startIdx;
        SkipWhitespace(textWithStrings, ref pos);
        if (pos + 1 < textWithStrings.Length && textWithStrings[pos] == '=' && textWithStrings[pos + 1] == '>')
        {
            pos += 2;
            int bodyStart = pos;
            int paren = 0, brace = 0, bracket = 0;
            for (int i = pos; i < textWithStrings.Length; i++)
            {
                if (TrySkipStringLiteral(textWithStrings, ref i)) continue;
                char ch = textWithStrings[i];
                if (ch == '(') paren++;
                else if (ch == ')') paren = Math.Max(0, paren - 1);
                else if (ch == '{') brace++;
                else if (ch == '}') brace = Math.Max(0, brace - 1);
                else if (ch == '[') bracket++;
                else if (ch == ']') bracket = Math.Max(0, bracket - 1);
                else if (ch == ';' && paren == 0 && brace == 0 && bracket == 0)
                    return textWithStrings.Substring(bodyStart, i - bodyStart);
            }
            return string.Empty;
        }
        if (pos < textWithStrings.Length && textWithStrings[pos] == '{')
        {
            int close = FindMatchingBraceRespectingStrings(textWithStrings, pos);
            return close > pos ? textWithStrings.Substring(pos + 1, close - pos - 1) : string.Empty;
        }
        return string.Empty;
    }

    private static List<string> ExtractStringLiterals(string expr)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(expr)) return result;
        foreach (Match m in StringLiteralRegex.Matches(expr))
        {
            string tok = m.Value;
            if (tok.StartsWith("@\"", StringComparison.Ordinal) && tok.Length >= 3)
                result.Add(tok.Substring(2, tok.Length - 3).Replace("\"\"", "\"", StringComparison.Ordinal));
            else if (tok.Length >= 2)
                result.Add(tok.Substring(1, tok.Length - 2).Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal));
        }
        return result;
    }

    private static int IndexOfOutsideStrings(string s, int startIdx, char target)
    {
        for (int i = startIdx; i < s.Length; i++)
        {
            if (TrySkipStringLiteral(s, ref i)) continue;
            if (s[i] == target) return i;
        }
        return -1;
    }

    private static int FindMatchingBraceRespectingStrings(string s, int openIdx)
    {
        int depth = 0;
        for (int i = openIdx; i < s.Length; i++)
        {
            if (TrySkipStringLiteral(s, ref i)) continue;
            if (s[i] == '{') depth++;
            else if (s[i] == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static bool TrySkipStringLiteral(string s, ref int i)
    {
        char c = s[i];
        if (c == '@' && i + 1 < s.Length && s[i + 1] == '"')
        {
            i += 2;
            while (i < s.Length)
            {
                if (s[i] == '"')
                {
                    if (i + 1 < s.Length && s[i + 1] == '"') { i += 2; continue; }
                    return true;
                }
                i++;
            }
            return true;
        }
        if (c == '"' || c == '\'')
        {
            char quote = c;
            i++;
            while (i < s.Length)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { i += 2; continue; }
                if (s[i] == quote) return true;
                i++;
            }
            return true;
        }
        return false;
    }

    private static List<ExtensionUnitInfo> DiscoverExtensionUnits(string srcRoot, string[] allCsFiles)
    {
        var units = new List<ExtensionUnitInfo>();
        foreach (string file in allCsFiles)
        {
            string rel = Rel(srcRoot, file);
            if (string.Equals(rel, "Core/Modules/ExtensionUnit.cs", StringComparison.Ordinal))
                continue;

            string clean = Clean(file);
            if (clean.IndexOf("ExtensionUnit", StringComparison.Ordinal) < 0)
                continue;

            string fileNs = ExtractPrimaryNamespace(clean);
            foreach (Match m in ExtensionUnitDeclRegex.Matches(clean))
            {
                string modifiers = m.Groups[1].Value;
                if (Regex.IsMatch(modifiers, @"\babstract\b"))
                    continue;

                string className = m.Groups[2].Value;
                string[] parts = rel.Split('/');
                bool isCore = parts.Length >= 2 && string.Equals(parts[0], "Core", StringComparison.Ordinal);
                string featureName = !isCore && parts.Length >= 2 && string.Equals(parts[0], "Features", StringComparison.Ordinal)
                    ? parts[1]
                    : null;
                string owner = isCore
                    ? "Core." + className
                    : (featureName ?? "Unknown");

                units.Add(new ExtensionUnitInfo
                {
                    ClassName = className,
                    RelativePath = rel,
                    FullPath = file,
                    ModuleOwner = owner,
                    FeatureName = featureName,
                    IsCore = isCore,
                    FileNamespace = fileNs,
                });
            }
        }
        return units;
    }

    private static List<string> FindWideDelegateBagBindMethods(string clean, string rel, int maxDelegates)
    {
        var violations = new List<string>();
        foreach (Match m in BindMethodDeclRegex.Matches(clean))
        {
            int openParen = clean.IndexOf('(', m.Index + m.Length - 1);
            if (openParen < 0) continue;
            int closeParen = FindMatchingParen(clean, openParen);
            if (closeParen < 0) continue;

            string paramList = clean.Substring(openParen + 1, closeParen - openParen - 1);
            List<string> parameters = SplitTopLevelParameters(paramList);
            int delegateCount = 0;
            foreach (string p in parameters)
            {
                if (DelegateParamTypeRegex.IsMatch(p))
                    delegateCount++;
            }

            if (delegateCount > maxDelegates)
            {
                int line = CountLinesUpTo(clean, m.Index);
                violations.Add($"{rel}:{line}: {m.Groups[1].Value}(...) has {delegateCount} Func/Action parameters (> {maxDelegates})");
            }
        }
        return violations;
    }

    private static List<string> SplitTopLevelParameters(string paramList)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(paramList)) return result;

        int angle = 0;
        int paren = 0;
        int start = 0;
        for (int i = 0; i < paramList.Length; i++)
        {
            char ch = paramList[i];
            if (ch == '<') angle++;
            else if (ch == '>') angle = Math.Max(0, angle - 1);
            else if (ch == '(') paren++;
            else if (ch == ')') paren = Math.Max(0, paren - 1);
            else if (ch == ',' && angle == 0 && paren == 0)
            {
                result.Add(paramList.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        result.Add(paramList.Substring(start).Trim());
        return result;
    }

    private static List<RegistrationEntry> CollectModulePatchRegistrations(
        string srcRoot, string[] allCsFiles, List<ExtensionUnitInfo> extensionUnits)
    {
        var results = new List<RegistrationEntry>();

        // Direct FeatureModule subclasses + Core/Mission patch-list helper files
        var ownerByRelPath = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Core/Effects/CoreEffectsModules.cs"] = "Core.Effects",
            ["Core/Modules/MissionProfileModule.cs"] = "Core.MissionProfile",
            ["Core/Game/BoscaliMission.cs"] = "Core.MissionProfile",
            ["Core/Game/MissionContentPatches.cs"] = "Core.MissionProfile",
            ["Core/Game/AiPilotPatches.cs"] = "Core.MissionProfile",
            ["Features/Mission/Patches/GamemodePatches.cs"] = "Mission",
            ["Features/Mission/Patches/PmcPatches.cs"] = "Mission",
            ["Features/Mission/Patches/SpooktoberPatches.cs"] = "Mission",
            ["Features/Mission/Patches/AresPatches.cs"] = "Mission",
            // VanguardArsenalUnit spreads this facade's PatchTypes (`.. Vanguard2OrdnanceWiring.PatchTypes`) rather than listing the typeofs itself.
            ["Features/Aircraft/Runtime/Vanguard2OrdnanceWiring.cs"] = "Aircraft",
        };

        var unitOwnerByRelPath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ExtensionUnitInfo unit in extensionUnits)
        {
            if (unit.IsCore || (!string.IsNullOrEmpty(unit.FeatureName) &&
                unit.RelativePath.StartsWith($"Features/{unit.FeatureName}/Runtime/", StringComparison.Ordinal)))
            {
                unitOwnerByRelPath[unit.RelativePath] = unit.ModuleOwner;
            }
        }

        foreach (string file in allCsFiles)
        {
            string rel = Rel(srcRoot, file);
            string owner = null;
            if (ownerByRelPath.TryGetValue(rel, out string mapped))
            {
                owner = mapped;
            }
            else if (unitOwnerByRelPath.TryGetValue(rel, out string unitOwner))
            {
                owner = unitOwner;
            }
            else if (rel.EndsWith("Module.cs", StringComparison.Ordinal) && rel.StartsWith("Features/", StringComparison.Ordinal))
            {
                owner = rel.Split('/')[1];
            }

            if (owner == null) continue;

            string raw = File.ReadAllText(file);
            string clean = StripCommentsAndStrings(raw);
            List<string> usings = ExtractUsings(clean);
            string fileNs = ExtractPrimaryNamespace(clean);

            // Extract typeof(...) from PatchTypes / Patches / Types / All declarations
            // Covers:
            //   public override Type[] PatchTypes => ...;
            //   public override Type[] PatchTypes { get { ... } }
            //   private static readonly Type[] Patches = ...;
            //   internal static readonly Type[] PatchTypes/Types/All = ...;
            foreach (var (outerClass, blockBody) in ExtractPatchListBlocks(clean))
            {
                foreach (Match m in Regex.Matches(blockBody, @"\btypeof\(\s*([A-Za-z0-9_.]+)\s*\)"))
                {
                    int beforeIdx = Math.Max(0, m.Index - 16);
                    string before = blockBody.Substring(beforeIdx, m.Index - beforeIdx);
                    if (before.Contains("!=", StringComparison.Ordinal) || before.Contains("==", StringComparison.Ordinal))
                        continue;

                    results.Add(new RegistrationEntry
                    {
                        TypeToken = m.Groups[1].Value,
                        ModuleOwner = owner,
                        FileNamespace = fileNs,
                        OuterClass = outerClass,
                        Usings = usings,
                        SourcePath = rel,
                    });
                }
            }
        }

        return results;
    }

    private static IEnumerable<(string OuterClass, string Body)> ExtractPatchListBlocks(string clean)
    {
        var results = new List<(string, string)>();
        var stack = new Stack<(string Kind, string Name)>();
        int paren = 0;
        int stmtStart = 0;

        for (int i = 0; i < clean.Length; i++)
        {
            char ch = clean[i];
            if (ch == '(') paren++;
            else if (ch == ')') paren = Math.Max(0, paren - 1);
            else if (ch == ';' && paren == 0)
            {
                string stmt = clean.Substring(stmtStart, i - stmtStart);
                if (IsPatchListDeclaration(stmt))
                {
                    results.Add((CurrentClassScope(stack), stmt));
                }
                stmtStart = i + 1;
            }
            else if (ch == '{' && paren == 0)
            {
                string header = clean.Substring(stmtStart, i - stmtStart);
                Match nsMatch = Regex.Match(header.Trim(), @"\bnamespace\s+([A-Za-z0-9_.]+)\s*$");
                Match clsMatch = Regex.Match(header, @"\b(?:class|struct)\s+([A-Za-z0-9_]+)\b");
                if (nsMatch.Success)
                {
                    stack.Push(("ns", nsMatch.Groups[1].Value));
                }
                else if (clsMatch.Success)
                {
                    stack.Push(("cls", clsMatch.Groups[1].Value));
                }
                else if (IsPatchListDeclaration(header))
                {
                    int close = FindMatchingBrace(clean, i);
                    if (close > i)
                    {
                        string body = clean.Substring(i + 1, close - i - 1);
                        results.Add((CurrentClassScope(stack), header + "{" + body + "}"));
                        i = close;
                        // Skip optional trailing semicolon after array initializer
                        while (i + 1 < clean.Length && char.IsWhiteSpace(clean[i + 1])) i++;
                        if (i + 1 < clean.Length && clean[i + 1] == ';') i++;
                        stmtStart = i + 1;
                        continue;
                    }
                    stack.Push(("blk", null));
                }
                else
                {
                    stack.Push(("blk", null));
                }
                stmtStart = i + 1;
            }
            else if (ch == '}' && paren == 0)
            {
                if (stack.Count > 0) stack.Pop();
                stmtStart = i + 1;
            }
        }
        return results;
    }

    private static bool IsPatchListDeclaration(string text) =>
        Regex.IsMatch(text, @"\bType\[\s*\]\s+(PatchTypes|Patches|Types|All)\b");

    private static string CurrentClassScope(Stack<(string Kind, string Name)> stack)
    {
        var cls = new List<string>();
        var items = stack.ToArray();
        for (int i = items.Length - 1; i >= 0; i--)
        {
            if (items[i].Kind == "cls" && items[i].Name != null)
                cls.Add(items[i].Name);
        }
        return string.Join(".", cls);
    }

    private static string ResolvePatchType(RegistrationEntry reg, Dictionary<string, ParsedPatchClass> patchClasses)
    {
        string token = reg.TypeToken;
        var candidates = new List<string>();

        if (patchClasses.ContainsKey(token))
            candidates.Add(token);

        if (!string.IsNullOrEmpty(reg.FileNamespace))
        {
            if (!string.IsNullOrEmpty(reg.OuterClass))
            {
                string nested = reg.FileNamespace + "." + reg.OuterClass + "." + token;
                if (patchClasses.ContainsKey(nested))
                    return nested;
            }

            string inNs = reg.FileNamespace + "." + token;
            if (patchClasses.ContainsKey(inNs))
                return inNs;
        }

        foreach (string u in reg.Usings)
        {
            string qualified = u + "." + token;
            if (patchClasses.ContainsKey(qualified))
                candidates.Add(qualified);
        }

        if (candidates.Count == 1) return candidates[0];

        // Match nested or sub-namespace under the file's root namespace / usings
        var suffixMatches = new List<string>();
        string suffix = "." + token;
        foreach (string fullName in patchClasses.Keys)
        {
            if (!fullName.EndsWith(suffix, StringComparison.Ordinal)) continue;
            if (!string.IsNullOrEmpty(reg.FileNamespace) && fullName.StartsWith(reg.FileNamespace + ".", StringComparison.Ordinal))
                return fullName;
            foreach (string u in reg.Usings)
            {
                if (fullName.StartsWith(u + ".", StringComparison.Ordinal))
                    suffixMatches.Add(fullName);
            }
        }

        if (suffixMatches.Count == 1) return suffixMatches[0];
        if (candidates.Count > 1) return null;

        // Global fallback if unique across repo
        var globalMatches = patchClasses.Keys.Where(k => k.EndsWith(suffix, StringComparison.Ordinal)).ToList();
        return globalMatches.Count == 1 ? globalMatches[0] : null;
    }

    private static List<string> ExtractUsings(string clean)
    {
        var usings = new List<string>();
        foreach (Match m in Regex.Matches(clean, @"(?m)^\s*(?:global\s+)?using\s+([A-Za-z0-9_.]+)\s*;"))
            usings.Add(m.Groups[1].Value);
        return usings;
    }

    private static string ExtractPrimaryNamespace(string clean)
    {
        Match m = Regex.Match(clean, @"(?m)^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static List<(string Name, int Line, string Body)> ExtractUnityHotLoopMethods(
        string clean, bool includeUiRenderCallbacks = false)
    {
        var results = new List<(string, int, string)>();
        string pattern = includeUiRenderCallbacks
            ? @"(?:^|[\s\]])(?:(?:public|internal|private|protected|virtual|override|sealed|new|static|unsafe)\s+)*(?:void|IEnumerator)\s+(?:(Update|LateUpdate|FixedUpdate|OnLate)\s*\(\s*\)|(OnBeginCamera)\s*\([^)]*\))\s*(?:=>)?\s*$"
            : @"(?:^|[\s\]])(?:(?:public|internal|private|protected|virtual|override|sealed|new|static|unsafe)\s+)*(?:void|IEnumerator)\s+(Update|LateUpdate|FixedUpdate)\s*\(\s*\)\s*(?:=>)?\s*$";
        var hotMethodRegex = new Regex(pattern, RegexOptions.Singleline);

        int paren = 0;
        int stmtStart = 0;
        for (int i = 0; i < clean.Length; i++)
        {
            char ch = clean[i];
            if (ch == '(') paren++;
            else if (ch == ')') paren = Math.Max(0, paren - 1);
            else if (ch == ';' && paren == 0)
            {
                string stmt = clean.Substring(stmtStart, i - stmtStart);
                int arrow = stmt.IndexOf("=>", StringComparison.Ordinal);
                if (arrow > 0)
                {
                    string head = stmt.Substring(0, arrow).Trim();
                    Match m = hotMethodRegex.Match(head);
                    if (m.Success)
                    {
                        string name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                        int line = CountLinesUpTo(clean, stmtStart);
                        results.Add((name, line, stmt.Substring(arrow + 2)));
                    }
                }
                stmtStart = i + 1;
            }
            else if (ch == '{' && paren == 0)
            {
                string header = clean.Substring(stmtStart, i - stmtStart).Trim();
                Match m = hotMethodRegex.Match(header);
                if (m.Success)
                {
                    int close = FindMatchingBrace(clean, i);
                    if (close > i)
                    {
                        string name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                        int line = CountLinesUpTo(clean, i);
                        results.Add((name, line, clean.Substring(i + 1, close - i - 1)));
                        i = close;
                    }
                }
                stmtStart = i + 1;
            }
            else if (ch == '}' && paren == 0)
            {
                stmtStart = i + 1;
            }
        }
        return results;
    }

    private static List<(int Line, string Body)> ExtractCatchBodies(string clean)
    {
        var results = new List<(int, string)>();
        int idx = 0;
        while (idx < clean.Length)
        {
            Match m = CatchHeaderRegex.Match(clean, idx);
            if (!m.Success) break;
            int pos = m.Index + m.Length;
            SkipWhitespace(clean, ref pos);
            if (pos < clean.Length && clean[pos] == '(')
            {
                pos = FindMatchingParen(clean, pos);
                if (pos < 0) break;
                pos++;
                SkipWhitespace(clean, ref pos);
            }
            if (pos + 4 <= clean.Length && string.Compare(clean, pos, "when", 0, 4, StringComparison.Ordinal) == 0 &&
                (pos + 4 == clean.Length || !char.IsLetterOrDigit(clean[pos + 4])))
            {
                pos += 4;
                SkipWhitespace(clean, ref pos);
                if (pos < clean.Length && clean[pos] == '(')
                {
                    pos = FindMatchingParen(clean, pos);
                    if (pos < 0) break;
                    pos++;
                    SkipWhitespace(clean, ref pos);
                }
            }
            if (pos < clean.Length && clean[pos] == '{')
            {
                int close = FindMatchingBrace(clean, pos);
                if (close > pos)
                {
                    int line = CountLinesUpTo(clean, m.Index);
                    results.Add((line, clean.Substring(pos + 1, close - pos - 1)));
                }
            }
            idx = m.Index + m.Length;
        }
        return results;
    }

    private static void SkipWhitespace(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
    }

    private static int FindMatchingParen(string s, int openIdx)
    {
        int depth = 0;
        for (int i = openIdx; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static int FindMatchingBrace(string s, int openIdx)
    {
        int depth = 0;
        for (int i = openIdx; i < s.Length; i++)
        {
            if (s[i] == '{') depth++;
            else if (s[i] == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static int CountLinesUpTo(string s, int index)
    {
        int lines = 1;
        for (int i = 0; i < index && i < s.Length; i++)
            if (s[i] == '\n') lines++;
        return lines;
    }
}
