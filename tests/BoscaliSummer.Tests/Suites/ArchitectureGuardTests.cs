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

        TestRunner.Run("Invariant 2: Zero direct cross-feature references between the 10 feature modules", () =>
        {
            string featuresRoot = Path.Combine(srcRoot, "Features");
            string[] featureDirs = Directory.GetDirectories(featuresRoot)
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

            TestRunner.AssertEqual(10, featureDirs.Length, "expected exactly 10 feature directories");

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

            List<RegistrationEntry> registrations = CollectModulePatchRegistrations(srcRoot, allCsFiles);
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

        TestRunner.EndSuite();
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

    private static List<RegistrationEntry> CollectModulePatchRegistrations(string srcRoot, string[] allCsFiles)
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
            // AircraftModule adds this facade's PatchTypes (types.AddRange) rather than listing the typeofs itself.
            ["Features/Aircraft/Runtime/Vanguard2OrdnanceWiring.cs"] = "Aircraft",
        };

        foreach (string file in allCsFiles)
        {
            string rel = Rel(srcRoot, file);
            string owner = null;
            if (ownerByRelPath.TryGetValue(rel, out string mapped))
            {
                owner = mapped;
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
            ? @"(?:^|\s)(?:public|internal|private|protected|virtual|override|sealed|new|static|\s)+\s*(?:void|IEnumerator)\s+(?:(Update|LateUpdate|FixedUpdate|OnLate)\s*\(\s*\)|(OnBeginCamera)\s*\([^)]*\))\s*(?:=>)?\s*$"
            : @"(?:^|\s)(?:public|internal|private|protected|virtual|override|sealed|new|static|\s)+\s*(?:void|IEnumerator)\s+(Update|LateUpdate|FixedUpdate)\s*\(\s*\)\s*(?:=>)?\s*$";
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
