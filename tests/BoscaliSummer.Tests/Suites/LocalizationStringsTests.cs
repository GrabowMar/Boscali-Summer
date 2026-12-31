using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class LocalizationStringsTests
{
    private static readonly HashSet<string> AllowedEmptyConstants = new HashSet<string>(StringComparer.Ordinal)
    {
        "BoscaliSummer.Core.Ui.MfdStrings+Encyclopedia.FooterDoc",
    };

    private static readonly Regex HasLetterRegex = new Regex(@"[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex UnitOrKeyOnlyRegex = new Regex(@"^[0-9+\-.,:/%\s×xXkmMsShHzZ°#·]+$", RegexOptions.Compiled);

    public static void Run()
    {
        TestRunner.BeginSuite("91. Localization (MfdStrings Completeness, LOC Budget & Hardcoded-UI Regression Guard)");

        TestRunner.Run("Every MfdStrings*.cs partial stays <= 900 LOC and declares no Unity/game imports", () =>
        {
            string srcRoot = TestRepo.Path("src");
            string uiDir = Path.Combine(srcRoot, "Core", "Ui");
            string[] files = Directory.GetFiles(uiDir, "MfdStrings*.cs", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            TestRunner.Assert(files.Length >= 6, $"expected >= 6 MfdStrings*.cs files, found {files.Length}");

            var violations = new List<string>();
            foreach (string path in files)
            {
                string rel = Path.GetRelativePath(srcRoot, path).Replace('\\', '/');
                int loc = File.ReadAllLines(path).Length;
                if (loc > 900)
                    violations.Add($"{rel}: {loc} LOC exceeds 900 LOC ceiling");

                string text = File.ReadAllText(path);
                if (Regex.IsMatch(text, @"^\s*using\s+(UnityEngine|TMPro|NuclearOption|Mirage|BepInEx|HarmonyLib)\b", RegexOptions.Multiline))
                    violations.Add($"{rel}: must remain pure (zero Unity/game/Harmony imports)");
            }

            TestRunner.Assert(violations.Count == 0,
                "MfdStrings partial violations:\n  - " + string.Join("\n  - ", violations));
        });

        TestRunner.Run("All MfdStrings constants and typed format methods produce valid non-null strings on edge inputs", () =>
        {
            var issues = new List<string>();
            int constantCount = 0;
            int methodCount = 0;

            foreach (Type type in EnumerateTypes(typeof(MfdStrings)))
            {
                FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                foreach (FieldInfo field in fields)
                {
                    if (field.FieldType != typeof(string)) continue;
                    constantCount++;
                    string value = (string)field.GetValue(null);
                    string id = type.FullName + "." + field.Name;
                    if (value == null)
                        issues.Add($"{id} is null");
                    else if (value.Length == 0 && !AllowedEmptyConstants.Contains(id))
                        issues.Add($"{id} is empty");
                }

                MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                foreach (MethodInfo method in methods)
                {
                    // The private ones are the lookup behind Show, where null means "not found".
                    if (method.IsPrivate || method.IsSpecialName || method.ReturnType != typeof(string) || method.ContainsGenericParameters)
                        continue;

                    ParameterInfo[] parameters = method.GetParameters();
                    if (!CanSynthesizeArgs(parameters)) continue;
                    methodCount++;

                    string id = type.FullName + "." + method.Name;
                    CheckMethodSample(method, parameters, mode: 0, id, issues);
                    CheckMethodSample(method, parameters, mode: 1, id, issues);
                    CheckMethodSample(method, parameters, mode: 2, id, issues);
                }
            }

            TestRunner.Assert(constantCount >= 100, $"expected >= 100 MfdStrings string constants, saw {constantCount}");
            TestRunner.Assert(methodCount >= 20, $"expected >= 20 MfdStrings format methods, saw {methodCount}");
            TestRunner.Assert(issues.Count == 0,
                "MfdStrings reflection sanity failures:\n  - " + string.Join("\n  - ", issues.Take(40)));
        });

        TestRunner.Run("AvionicsLib localization seams (MapPicker, AirfieldLook) keep safe fallbacks and honor host overrides", () =>
        {
            Func<string> prevPrompt = MapPicker.DefaultPromptResolver;
            Func<AirfieldUse, string> prevWhy = AirfieldLook.WhyResolver;
            const string owner = "loc.test.picker";
            try
            {
                MapPicker.Disarm(owner);
                MapPicker.DefaultPromptResolver = null;
                TestRunner.Assert(MapPicker.TryArm(owner, MapPicker.GestureLeft, null), "arm with fallback prompt");
                TestRunner.AssertEqual(MfdStrings.Console.ArmedClickMap, MapPicker.Prompt, "fallback matches MfdStrings default");
                MapPicker.Disarm(owner);

                MapPicker.DefaultPromptResolver = () => "CUSTOM PROMPT";
                TestRunner.Assert(MapPicker.TryArm(owner, MapPicker.GestureLeft, ""), "arm with custom prompt resolver");
                TestRunner.AssertEqual("CUSTOM PROMPT", MapPicker.Prompt, "resolver overrides empty prompt");
                MapPicker.Disarm(owner);

                AirfieldLook.WhyResolver = null;
                TestRunner.AssertEqual("no aircraft here", AirfieldLook.Why(AirfieldUse.NoAircraft), "AirfieldLook fallback");
                AirfieldLook.WhyResolver = MfdStrings.Avionics.AirfieldUseWhy;
                TestRunner.AssertEqual(MfdStrings.Avionics.AirfieldUseWhy(AirfieldUse.NoHangars), AirfieldLook.Why(AirfieldUse.NoHangars), "bound AirfieldLook resolver");
                TestRunner.AssertEqual("", AirfieldLook.Why(AirfieldUse.Open), "Open airfield has no blocker copy");
            }
            finally
            {
                MapPicker.Disarm(owner);
                MapPicker.DefaultPromptResolver = prevPrompt;
                AirfieldLook.WhyResolver = prevWhy;
            }
        });

        TestRunner.Run("Hangar and MFD presentation files have zero hardcoded user-facing literals bypassing MfdStrings", () =>
        {
            string srcRoot = TestRepo.Path("src");
            List<string> files = CollectScannedUiFiles(srcRoot);
            TestRunner.Assert(files.Count >= 20, $"expected >= 20 Hangar/MFD UI files, found {files.Count}");

            var hits = new List<string>();
            foreach (string path in files)
            {
                string rel = Path.GetRelativePath(srcRoot, path).Replace('\\', '/');
                string source = File.ReadAllText(path);
                ScanFileForHardcodedUiStrings(rel, source, hits);
            }

            TestRunner.Assert(hits.Count == 0,
                $"Found {hits.Count} hardcoded user-facing UI literal(s) bypassing MfdStrings:\n  - " +
                string.Join("\n  - ", hits.Take(50)));
        });

        TestRunner.Run("A language replaces fields and shown texts, keeps English where it says nothing, and can be taken back", () =>
        {
            var warnings = new List<string>();
            var fields = new Dictionary<string, string> { ["Console.Next"] = "Weiter", ["Settings.On"] = "Ein", ["Chrome.NoSuchField"] = "x" };
            var texts = new Dictionary<string, string>
            {
                ["Attack {0} with {1}"] = "Mit {1} auf {0}", ["Next leg"] = "Nächster Abschnitt", ["Ammo {0}"] = "Munition {1}",
                ["{0} {0:track|tracks} left"] = "noch {0} {0:Kontakt|Kontakte}", ["Radar"] = "Radar an", ["dug in"] = "eingegraben",
                ["· Traced {0}%"] = "· Spur {0}%", ["Tanks"] = "Panzer",
            };
            try
            {
                int used = MfdStrings.Apply("de", fields, texts, warnings.Add);
                TestRunner.AssertEqual(9, used, "wordings used");
                TestRunner.AssertEqual(1, warnings.Count, "a value the English text does not have is refused");
                TestRunner.AssertEqual("Weiter", MfdStrings.Console.Next, "field");
                TestRunner.AssertEqual("Prev", MfdStrings.Console.Prev, "a field without a translation stays English");
                TestRunner.AssertEqual("Next", MfdStrings.Source("Weiter"), "way back to the English wording");
                TestRunner.AssertEqual("Mit Radar an auf Kosmos-7", MfdStrings.Show("Attack Kosmos-7 with radar"), "values are looked up too");
                TestRunner.AssertEqual("NÄCHSTER ABSCHNITT", MfdStrings.Show("NEXT LEG"), "capitals stay capitals");
                TestRunner.AssertEqual("noch 1 Kontakt", MfdStrings.Show("1 track left"), "one");
                TestRunner.AssertEqual("noch 5 Kontakte", MfdStrings.Show("5 tracks left"), "many");
                TestRunner.AssertEqual("Eingegraben · 40%".ToLowerInvariant(), MfdStrings.Show("dug in · 40%"), "parts of a line");
                TestRunner.AssertEqual("5 Panzer · Spur 40%", MfdStrings.Show("5 Tanks · Traced 40%"), "a counted word, and a key written with its dot");
                TestRunner.AssertEqual("+12% Panzer\n-3 Panzer", MfdStrings.Show("+12% Tanks\n-3 Tanks"), "a bonus or a loss");
                TestRunner.AssertEqual("Ammo 12", MfdStrings.Show("Ammo 12"), "a refused text stays English");
                TestRunner.AssertEqual("anything else", MfdStrings.Show("anything else"), "unknown text");
            }
            finally { MfdStrings.Apply(MfdStrings.English, null, null, null); }
            TestRunner.AssertEqual("Next", MfdStrings.Console.Next, "English again");
            TestRunner.AssertEqual("Next leg", MfdStrings.Show("Next leg"), "English text again");
        });

        TestRunner.Run("Plural forms follow the language", () =>
        {
            void Forms(string language, string expected)
            {
                string got = string.Concat(new[] { 0, 1, 2, 5, 11, 12, 21, 22, 25, 101 }.Select(n => MfdStrings.PluralForm(language, n).ToString()));
                TestRunner.AssertEqual(expected, got, language);
            }
            Forms("en", "1011111111");
            Forms("fr", "0011111111");
            Forms("pl", "2012222122");
            Forms("ru", "2012220120");
            Forms("zh-CN", "0000000000");
        });

        TestRunner.Run("Shipped language files are valid: known keys, the same values, the right number of plural forms", () =>
        {
            string folder = TestRepo.Path("lang");
            Dictionary<string, Dictionary<string, string>> english = ReadLanguage(Path.Combine(folder, "en.json"));
            var issues = new List<string>();
            foreach (MfdStrings.Entry entry in MfdStrings.Entries())
                if (!entry.Key.StartsWith("Credits.", StringComparison.Ordinal) && (!english["fields"].TryGetValue(entry.Key, out string text) || text != entry.Text))
                    issues.Add($"en.json is out of date at {entry.Key}: run LangTool export");
            foreach (string path in Directory.GetFiles(folder, "*.json"))
            {
                string code = Path.GetFileNameWithoutExtension(path);
                if (code == MfdStrings.English) continue;
                Dictionary<string, Dictionary<string, string>> file = ReadLanguage(path);
                int forms = new[] { 1, 2, 5, 21, 22, 25 }.Max(n => MfdStrings.PluralForm(code, n)) + 1, covered = 0;
                foreach (string part in new[] { "fields", "texts" })
                    foreach (KeyValuePair<string, string> line in file[part])
                    {
                        if (!english[part].TryGetValue(line.Key, out string original)) { issues.Add($"{code}: unknown key {line.Key}"); continue; }
                        covered++;
                        if (MfdStrings.Holes(line.Value) != MfdStrings.Holes(original)) issues.Add($"{code}: other values in {line.Key}: {line.Value}");
                        foreach (Match plural in Regex.Matches(line.Value, @"\{\d:([^}]*)\}"))
                            if (plural.Groups[1].Value.Split('|').Length != forms) issues.Add($"{code}: {line.Key} needs {forms} plural forms: {line.Value}");
                    }
                Console.WriteLine($"    {code}: {covered} of {english["fields"].Count + english["texts"].Count} wordings");
            }
            TestRunner.Assert(issues.Count == 0, $"{issues.Count} problems in lang/:\n  - " + string.Join("\n  - ", issues.Take(40)));
        });

        TestRunner.Run("Settings credits catalog entries are complete, non-empty, and TMP-glyph-safe", () =>
        {
            (string Group, MfdStrings.Credits.CreditEntry[] Entries)[] groups =
            {
                ("TeamAndThanks", MfdStrings.Credits.TeamAndThanks),
                ("ContributedCode", MfdStrings.Credits.ContributedCode),
                ("Inspirations", MfdStrings.Credits.Inspirations),
                ("AssetsAndAudio", MfdStrings.Credits.AssetsAndAudio),
            };

            var issues = new List<string>();
            var combined = new StringBuilder();

            void CheckGlyphs(string label, string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    issues.Add($"{label} is null or whitespace");
                    return;
                }
                foreach (char c in text)
                {
                    bool safe = (c >= 0x20 && c <= 0x7E) || c == '\n' || c == '\u00b7' || c == '\u2014' || c == '\u2026';
                    if (!safe)
                        issues.Add($"{label} contains unsupported TMP glyph U+{(int)c:X4} ('{c}')");
                }
                combined.AppendLine(text);
            }

            CheckGlyphs("BannerTitle", MfdStrings.Credits.BannerTitle);
            CheckGlyphs("Intro", MfdStrings.Credits.Intro);
            CheckGlyphs("SectionTeam", MfdStrings.Credits.SectionTeam);
            CheckGlyphs("SectionCode", MfdStrings.Credits.SectionCode);
            CheckGlyphs("SectionInspirations", MfdStrings.Credits.SectionInspirations);
            CheckGlyphs("SectionAssets", MfdStrings.Credits.SectionAssets);
            CheckGlyphs("SectionLicence", MfdStrings.Credits.SectionLicence);
            CheckGlyphs("LicenceBody", MfdStrings.Credits.LicenceBody);
            CheckGlyphs("DisclaimerBody", MfdStrings.Credits.DisclaimerBody);

            foreach (var (group, entries) in groups)
            {
                if (entries == null || entries.Length == 0)
                {
                    issues.Add($"{group} is empty");
                    continue;
                }
                for (int i = 0; i < entries.Length; i++)
                {
                    MfdStrings.Credits.CreditEntry entry = entries[i];
                    CheckGlyphs($"{group}[{i}].Name", entry.Name);
                    CheckGlyphs($"{group}[{i}].Detail", entry.Detail);
                    CheckGlyphs($"{group}[{i}].Tag", entry.Tag);
                }
            }

            string allText = combined.ToString();
            string[] requiredTokens =
            {
                "GrabowMar", "Gryphus", "Boscali Summer Discord", "qweaeqew", "nikkorap",
                "KuanMi", "Hollow-TerrainSystem", "toadstorm", "VolumetricCloudsCS1", "brogli",
                "mob-sakai", "SimonDarksideJ", "Shockfront", "BepInEx", "Crest", "Copernicus", "Poly Haven", "UIPlus",
            };
            foreach (string token in requiredTokens)
            {
                if (allText.IndexOf(token, StringComparison.Ordinal) < 0)
                    issues.Add($"missing required credit token '{token}'");
            }

            string[] forbiddenTokens =
            {
                "Marcin Grabowski", "GTA VI", "KAR-inspired", "Courier-inspired",
                "NoAtmoFX", "Kelly's Client Effects", "ShaderNightVision", "Expansion 2082",
            };
            foreach (string token in forbiddenTokens)
            {
                if (allText.IndexOf(token, StringComparison.Ordinal) >= 0)
                    issues.Add($"forbidden credit token '{token}' still present");
            }

            TestRunner.Assert(issues.Count == 0,
                "Credits catalog issues:\n  - " + string.Join("\n  - ", issues));
        });
    }

    private static Dictionary<string, Dictionary<string, string>> ReadLanguage(string path)
    {
        using System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        return json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
            .ToDictionary(p => p.Name, p => p.Value.EnumerateObject().ToDictionary(l => l.Name, l => l.Value.GetString(), StringComparer.Ordinal));
    }

    private static IEnumerable<Type> EnumerateTypes(Type root)
    {
        yield return root;
        foreach (Type nested in root.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            foreach (Type child in EnumerateTypes(nested))
                yield return child;
    }

    private static bool CanSynthesizeArgs(ParameterInfo[] parameters)
    {
        for (int i = 0; i < parameters.Length; i++)
        {
            Type t = parameters[i].ParameterType;
            if (t.IsByRef) return false;
            if (t == typeof(string) || t == typeof(int) || t == typeof(uint) || t == typeof(long) ||
                t == typeof(float) || t == typeof(double) || t == typeof(bool) || t == typeof(byte) ||
                t.IsEnum)
                continue;
            return false;
        }
        return true;
    }

    private static void CheckMethodSample(MethodInfo method, ParameterInfo[] parameters, int mode, string id, List<string> issues)
    {
        var args = new object[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            args[i] = MakeSampleValue(parameters[i].ParameterType, mode);

        try
        {
            object result = method.Invoke(null, args);
            if (result == null)
                issues.Add($"{id} returned null (mode {mode})");
        }
        catch (Exception ex)
        {
            Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            issues.Add($"{id} threw {inner.GetType().Name}: {inner.Message} (mode {mode})");
        }
    }

    private static object MakeSampleValue(Type t, int mode)
    {
        if (t == typeof(string)) return mode == 0 ? "" : mode == 1 ? "SAMPLE" : "A";
        if (t == typeof(int)) return mode == 0 ? 0 : mode == 1 ? 1 : 42;
        if (t == typeof(uint)) return mode == 0 ? 0u : mode == 1 ? 1u : 42u;
        if (t == typeof(long)) return mode == 0 ? 0L : mode == 1 ? 1L : 42L;
        if (t == typeof(byte)) return mode == 0 ? (byte)0 : mode == 1 ? (byte)1 : (byte)2;
        if (t == typeof(float)) return mode == 0 ? 0f : mode == 1 ? 1.5f : 100f;
        if (t == typeof(double)) return mode == 0 ? 0d : mode == 1 ? 1.5d : 100d;
        if (t == typeof(bool)) return mode != 0;
        if (t.IsEnum)
        {
            Array values = Enum.GetValues(t);
            if (values.Length == 0) return Activator.CreateInstance(t);
            return values.GetValue(mode % values.Length);
        }
        return null;
    }

    private static List<string> CollectScannedUiFiles(string srcRoot)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddGlob(files, Path.Combine(srcRoot, "Features", "Aircraft", "Presentation"), "Hangar*.cs");
        AddFile(files, Path.Combine(srcRoot, "Features", "Aircraft", "Presentation", "Ch56HangarPodStrip.cs"));

        string cmd = Path.Combine(srcRoot, "Features", "Command", "Presentation");
        foreach (string pattern in new[]
        {
            "MfdRail*.cs", "MfdFieldLog.cs", "MfdMapControls.cs", "MfdMapInteractions.cs",
            "MfdNewsTicker*.cs", "MapContext*.cs", "SatelliteConsole*.cs", "VanillaMfdRebuild*.cs",
            "DroneMfdPanel.cs", "StrMfdPanel*.cs",
            "FactionEconomyView.cs", "JobCard.cs", "QuickMapScreen.cs", "ReliefMapHud.cs",
        })
            AddGlob(files, cmd, pattern);

        AddGlob(files, Path.Combine(srcRoot, "Features", "Multiplayer", "Presentation"), "CommsMfdPanel*.cs");
        AddFile(files, Path.Combine(srcRoot, "Features", "Radio", "Presentation", "RadioMfdPanel.cs"));
        AddGlob(files, Path.Combine(srcRoot, "Features", "Support", "Presentation"), "OpsSitesPanel*.cs");
        AddFile(files, Path.Combine(srcRoot, "Features", "Support", "Presentation", "OpsPanelText.cs"));
        AddFile(files, Path.Combine(srcRoot, "Features", "Theater", "Presentation", "EncyclopediaMfdPanel.cs"));
        AddGlob(files, Path.Combine(srcRoot, "Features", "Wing", "Presentation"), "SqdMfdPanel*.cs");
        AddFile(files, Path.Combine(srcRoot, "Features", "Wing", "Presentation", "WmcPanel.cs"));
        AddFile(files, Path.Combine(srcRoot, "Features", "World", "Presentation", "WeatherMfdPanel.cs"));

        string coreUi = Path.Combine(srcRoot, "Core", "Ui");
        AddGlob(files, coreUi, "SettingsMfdPanel*.cs");
        AddFile(files, Path.Combine(coreUi, "MiscMfdPanel.cs"));
        AddFile(files, Path.Combine(coreUi, "HelpMiscTab.cs"));
        AddFile(files, Path.Combine(coreUi, "PauseMenuSaves.cs"));
        AddFile(files, Path.Combine(coreUi, "KeyBindingReview.cs"));
        AddFile(files, Path.Combine(coreUi, "KeyBindControl.cs"));

        return files.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static void AddGlob(HashSet<string> set, string dir, string pattern)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string path in Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly))
            set.Add(path);
    }

    private static void AddFile(HashSet<string> set, string path)
    {
        if (File.Exists(path)) set.Add(path);
    }

    private static void ScanFileForHardcodedUiStrings(string rel, string rawSource, List<string> hits)
    {
        string code = StripCommentsPreservingNewlines(rawSource);
        CheckCall(rel, code, "AvText.Make(", argIndex: 3, hits);
        CheckCall(rel, code, "AvTip.Set(", argIndex: 1, hits);
        CheckCall(rel, code, "new AvControl.Spec(", argIndex: 0, hits);
        CheckCall(rel, code, "new AvCard(", argIndex: 3, hits);
        CheckCall(rel, code, ".Section(", argIndex: 1, hits);
    }

    private static void CheckCall(string rel, string code, string marker, int argIndex, List<string> hits)
    {
        int idx = 0;
        while ((idx = code.IndexOf(marker, idx, StringComparison.Ordinal)) >= 0)
        {
            if (idx > 0 && marker[0] != '.' && char.IsLetterOrDigit(code[idx - 1]))
            {
                idx += marker.Length;
                continue;
            }

            int openParen = idx + marker.Length - 1;
            if (!TryExtractArg(code, openParen, argIndex, out string arg, out int argStart))
            {
                idx += marker.Length;
                continue;
            }

            string trimmed = arg.Trim();
            if (TryReadPlainStringLiteral(trimmed, out string literal) && IsLikelyUserFacingEnglish(literal))
            {
                int line = CountLines(code, argStart);
                hits.Add($"{rel}:{line}: {marker}...) literal \"{literal}\"");
            }

            idx = openParen + 1;
        }
    }

    private static bool TryExtractArg(string code, int openParen, int targetIndex, out string arg, out int argStart)
    {
        int depth = 1;
        int current = 0;
        int start = openParen + 1;
        bool inStr = false;
        bool inChar = false;
        bool verbatim = false;

        for (int i = openParen + 1; i < code.Length; i++)
        {
            char c = code[i];
            if (inStr)
            {
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < code.Length && code[i + 1] == '"') { i++; continue; }
                        inStr = false;
                        verbatim = false;
                    }
                }
                else
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inStr = false;
                }
                continue;
            }
            if (inChar)
            {
                if (c == '\\') { i++; continue; }
                if (c == '\'') inChar = false;
                continue;
            }

            if (c == '"')
            {
                inStr = true;
                verbatim = i > 0 && code[i - 1] == '@';
            }
            else if (c == '\'')
            {
                inChar = true;
            }
            else if (c == '(' || c == '[' || c == '{')
            {
                depth++;
            }
            else if (c == ')' || c == ']' || c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    if (current == targetIndex)
                    {
                        arg = code.Substring(start, i - start);
                        argStart = start;
                        return true;
                    }
                    arg = null;
                    argStart = -1;
                    return false;
                }
            }
            else if (c == ',' && depth == 1)
            {
                if (current == targetIndex)
                {
                    arg = code.Substring(start, i - start);
                    argStart = start;
                    return true;
                }
                current++;
                start = i + 1;
            }
        }

        arg = null;
        argStart = -1;
        return false;
    }

    private static bool TryReadPlainStringLiteral(string expr, out string value)
    {
        value = null;
        if (expr.Length < 2) return false;

        // Ignore named arguments like `variant: "inert"` which are CSS/style tokens, not user prose.
        int colon = expr.IndexOf(':');
        if (colon > 0 && !expr.StartsWith("\"", StringComparison.Ordinal) && !expr.StartsWith("@\"", StringComparison.Ordinal))
        {
            string name = expr.Substring(0, colon).Trim();
            if (name == "titleText" || name == "captionText" || name == "label" || name == "tip" || name == "text")
                expr = expr.Substring(colon + 1).Trim();
            else
                return false;
        }

        if (expr.StartsWith("@\"", StringComparison.Ordinal) && expr.EndsWith("\"", StringComparison.Ordinal))
        {
            value = expr.Substring(2, expr.Length - 3).Replace("\"\"", "\"");
            return true;
        }

        if (expr.StartsWith("\"", StringComparison.Ordinal) && expr.EndsWith("\"", StringComparison.Ordinal))
        {
            // Reject concatenated expressions like "A" + x + "B".
            bool escaped = false;
            for (int i = 1; i < expr.Length - 1; i++)
            {
                char c = expr[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\') { escaped = true; continue; }
                if (c == '"') return false;
            }
            value = expr.Substring(1, expr.Length - 2);
            return true;
        }

        return false;
    }

    private static bool IsLikelyUserFacingEnglish(string literal)
    {
        if (string.IsNullOrWhiteSpace(literal)) return false;
        string trimmed = literal.Trim();
        if (trimmed.Length <= 1) return false;
        if (!HasLetterRegex.IsMatch(trimmed)) return false;
        if (UnitOrKeyOnlyRegex.IsMatch(trimmed)) return false;
        if (string.Equals(trimmed, "OK", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static string StripCommentsPreservingNewlines(string source)
    {
        var sb = new StringBuilder(source.Length);
        bool inStr = false, inChar = false, verbatim = false, lineComment = false, blockComment = false;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';

            if (lineComment)
            {
                if (c == '\n') { lineComment = false; sb.Append('\n'); }
                else sb.Append(' ');
                continue;
            }
            if (blockComment)
            {
                if (c == '*' && next == '/') { blockComment = false; sb.Append("  "); i++; }
                else sb.Append(c == '\n' ? '\n' : ' ');
                continue;
            }
            if (inStr)
            {
                sb.Append(c);
                if (verbatim)
                {
                    if (c == '"' && next == '"') { sb.Append(next); i++; }
                    else if (c == '"') { inStr = false; verbatim = false; }
                }
                else
                {
                    if (c == '\\' && i + 1 < source.Length) { sb.Append(next); i++; }
                    else if (c == '"') inStr = false;
                }
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < source.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }

            if (c == '/' && next == '/') { lineComment = true; sb.Append("  "); i++; }
            else if (c == '/' && next == '*') { blockComment = true; sb.Append("  "); i++; }
            else
            {
                if (c == '"') { inStr = true; verbatim = i > 0 && source[i - 1] == '@'; }
                else if (c == '\'') inChar = true;
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    private static int CountLines(string text, int index)
    {
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++)
            if (text[i] == '\n') line++;
        return line;
    }
}
