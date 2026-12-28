using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Boscali.Engine;

/// <summary>
/// <c>split</c>: moves members or whole types out of a large file, text unchanged, following a JSON plan. It refuses any
/// move that could change behaviour and puts everything back unless the result has the same <see cref="Shape"/>.
/// </summary>
internal static class Splitter
{
    /// <summary>File: path to split. Type: the type whose members move (default: the largest one in the file).</summary>
    private sealed record Plan(string File, string Type, Part[] Parts);

    /// <summary>
    /// File: path to create. Note: what this part holds, written above it. Members: names, <c>Name@line</c> for one
    /// overload, or <c>First..Last</c> for a run in source order. Types: top-level types to move whole.
    /// </summary>
    private sealed record Part(string File, string Note, string[] Members, string[] Types);

    public static int Run(Args args)
    {
        string root = args.Require("root");
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        Plan plan = JsonSerializer.Deserialize<Plan>(File.ReadAllText(args.Require("plan")), json) ?? throw new EngineException("empty plan");
        if (plan.Parts is not { Length: > 0 }) throw new EngineException("the plan has no parts");
        CSharpParseOptions options = Workspace.ParseOptions(args);

        SyntaxTree tree = Workspace.Parse(root, plan.File, options);
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        string rest = Split(tree, plan, output);
        foreach (string path in output.Keys)
            if (File.Exists(Path.Combine(root, path))) throw new EngineException($"{path} already exists");
        output[plan.File] = rest;
        PruneUsings(Workspace.Load(args), plan.File, output);

        VerifySameShape(tree, output, options);
        if (!args.Has("dry-run"))
            foreach ((string path, string text) in output) Write(Path.Combine(root, path), text, plan.File == path);
        using TextWriter rows = args.OpenOutput();
        foreach ((string path, string text) in output.OrderBy(o => o.Key, StringComparer.Ordinal))
            rows.WriteLine($"{path}\t{text.Count(c => c == '\n')}");
        return 0;
    }

    private static string Split(SyntaxTree tree, Plan plan, Dictionary<string, string> output)
    {
        string text = tree.GetText().ToString();
        string eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var unit = (CompilationUnitSyntax)tree.GetRoot();
        BaseNamespaceDeclarationSyntax ns = unit.Members.OfType<BaseNamespaceDeclarationSyntax>().SingleOrDefault()
            ?? throw new EngineException($"{plan.File}: expected exactly one namespace");
        TypeDeclarationSyntax main = MainType(ns, plan);
        var taken = new Dictionary<MemberDeclarationSyntax, string>();
        var removals = new List<TextSpan>();

        foreach (Part part in plan.Parts)
        {
            List<MemberDeclarationSyntax> members = (part.Members ?? Array.Empty<string>()).SelectMany(s => Select(main, s)).Distinct().OrderBy(m => m.SpanStart).ToList();
            List<MemberDeclarationSyntax> types = (part.Types ?? Array.Empty<string>()).SelectMany(s => SelectTypes(ns, s)).Distinct().OrderBy(m => m.SpanStart).ToList();
            if (members.Count + types.Count == 0) throw new EngineException($"{part.File}: nothing selected");
            foreach (MemberDeclarationSyntax moved in members.Concat(types))
            {
                if (!taken.TryAdd(moved, part.File)) throw new EngineException($"{SyntaxHelp.NameToken(moved).Text} is in both {taken[moved]} and {part.File}");
                if (moved.DescendantTrivia(descendIntoTrivia: true).Any(t => t.IsDirective)) throw new EngineException($"{SyntaxHelp.NameToken(moved).Text} contains a # directive; split around it by hand");
                removals.Add(moved.FullSpan);
            }
            output.Add(part.File, Render(text, eol, unit, ns, main, part, members, types));
        }
        RefuseOrderHazards(main, taken);
        RefuseStructFields(main, taken);

        if (taken.Keys.Any(m => m.Parent == main) && !main.Modifiers.Any(SyntaxKind.PartialKeyword))
            text = text.Insert(main.Keyword.SpanStart, "\u0001"); // marker, one character, replaced below
        int shift = text.Length - tree.GetText().Length;
        foreach (TextSpan span in removals.OrderByDescending(s => s.Start))
        {
            int start = span.Start + (shift > 0 && span.Start >= main.Keyword.SpanStart ? shift : 0);
            text = Tidy(text.Remove(start, span.Length), start, eol);
        }
        return text.Replace("\u0001", "partial ", StringComparison.Ordinal);
    }

    private static TypeDeclarationSyntax MainType(BaseNamespaceDeclarationSyntax ns, Plan plan)
    {
        List<TypeDeclarationSyntax> types = ns.Members.OfType<TypeDeclarationSyntax>().ToList();
        if (types.Count == 0) throw new EngineException($"{plan.File}: no class, struct or interface");
        if (string.IsNullOrEmpty(plan.Type)) return types.MaxBy(t => t.Span.Length);
        return types.FirstOrDefault(t => t.Identifier.Text == plan.Type) ?? throw new EngineException($"{plan.File}: no top-level type {plan.Type}");
    }

    private static IEnumerable<MemberDeclarationSyntax> SelectTypes(BaseNamespaceDeclarationSyntax ns, string name)
    {
        List<MemberDeclarationSyntax> hits = ns.Members.Where(m => SyntaxHelp.NameToken(m).Text == name).ToList();
        return hits.Count > 0 ? hits : throw new EngineException($"no top-level type {name}");
    }

    private static IEnumerable<MemberDeclarationSyntax> Select(TypeDeclarationSyntax type, string selector)
    {
        int range = selector.IndexOf("..", StringComparison.Ordinal);
        if (range < 0) return Matches(type, selector);
        int first = type.Members.IndexOf(Matches(type, selector[..range]).First()), last = type.Members.IndexOf(Matches(type, selector[(range + 2)..]).Last());
        if (last < first) throw new EngineException($"{selector}: the first member comes after the last");
        return type.Members.Skip(first).Take(last - first + 1);
    }

    private static List<MemberDeclarationSyntax> Matches(TypeDeclarationSyntax type, string selector)
    {
        string[] parts = selector.Split('@');
        List<MemberDeclarationSyntax> hits = type.Members.Where(m => Names(m).Contains(parts[0])
            && (parts.Length == 1 || SyntaxHelp.Line(SyntaxHelp.NameToken(m)) == int.Parse(parts[1]))).ToList();
        return hits.Count > 0 ? hits : throw new EngineException($"{type.Identifier.Text} has no member {selector}");
    }

    private static IEnumerable<string> Names(MemberDeclarationSyntax member) => member is BaseFieldDeclarationSyntax f
        ? f.Declaration.Variables.Select(v => v.Identifier.Text)
        : new[] { SyntaxHelp.NameToken(member).Text };

    /// <summary>
    /// Static initialisers run in file order, and the order between files is not promised. Two that depend on each other
    /// must therefore stay in one file.
    /// </summary>
    private static void RefuseOrderHazards(TypeDeclarationSyntax type, Dictionary<MemberDeclarationSyntax, string> taken)
    {
        List<MemberDeclarationSyntax> statics = type.Members
            .Where(m => m.Modifiers.Any(SyntaxKind.StaticKeyword) && Shape.Initialised(m)).ToList();
        foreach (MemberDeclarationSyntax user in statics)
        {
            HashSet<string> mentioned = user.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.Text).ToHashSet(StringComparer.Ordinal);
            foreach (MemberDeclarationSyntax used in statics.Where(s => s != user && Names(s).Any(mentioned.Contains)))
                if (taken.GetValueOrDefault(user) != taken.GetValueOrDefault(used))
                    throw new EngineException($"static {Names(user).First()} is initialised from {Names(used).First()}; keep both in the same file");
        }
    }

    private static void RefuseStructFields(TypeDeclarationSyntax type, Dictionary<MemberDeclarationSyntax, string> taken)
    {
        if (type is StructDeclarationSyntax && taken.Keys.Any(m => m.Parent == type && m is FieldDeclarationSyntax && !m.Modifiers.Any(SyntaxKind.StaticKeyword) && !m.Modifiers.Any(SyntaxKind.ConstKeyword)))
            throw new EngineException($"{type.Identifier.Text} is a struct; its fields must stay together in order");
    }

    private static string Render(
        string text, string eol, CompilationUnitSyntax unit, BaseNamespaceDeclarationSyntax ns, TypeDeclarationSyntax main,
        Part part, List<MemberDeclarationSyntax> members, List<MemberDeclarationSyntax> types)
    {
        var sb = new StringBuilder();
        foreach (UsingDirectiveSyntax u in unit.Usings) sb.Append(u.ToString()).Append(eol);
        if (unit.Usings.Count > 0) sb.Append(eol);
        bool block = ns is NamespaceDeclarationSyntax;
        sb.Append("namespace ").Append(ns.Name).Append(block ? eol + "{" + eol : ";" + eol + eol);
        string indent = block ? "    " : "";
        foreach (UsingDirectiveSyntax u in ns.Usings) sb.Append(indent).Append(u.ToString()).Append(eol);

        if (members.Count > 0)
        {
            foreach (string line in Wrap(part.Note, 118 - indent.Length)) sb.Append(indent).Append("// ").Append(line).Append(eol);
            string modifiers = string.Join(' ', main.Modifiers.Where(m => !m.IsKind(SyntaxKind.PartialKeyword)).Select(m => m.Text).Append("partial"));
            sb.Append(indent).Append(modifiers).Append(' ').Append(main.Keyword.Text).Append(' ').Append(main.Identifier.Text).Append(main.TypeParameterList).Append(eol);
            sb.Append(indent).Append('{').Append(eol);
            AppendBodies(sb, text, eol, members);
            sb.Append(indent).Append('}').Append(eol);
            if (types.Count > 0) sb.Append(eol);
        }
        AppendBodies(sb, text, eol, types);
        if (block) sb.Append('}').Append(eol);
        return sb.ToString();
    }

    private static void AppendBodies(StringBuilder sb, string text, string eol, List<MemberDeclarationSyntax> members)
    {
        bool first = true;
        foreach (MemberDeclarationSyntax member in members)
        {
            string body = text.Substring(member.FullSpan.Start, member.FullSpan.Length);
            if (first) while (body.StartsWith(eol, StringComparison.Ordinal)) body = body[eol.Length..];
            if (!body.EndsWith(eol, StringComparison.Ordinal)) body += eol;
            sb.Append(body);
            first = false;
        }
    }

    /// <summary>After a removal: no blank line right after an opening brace, and never two blank lines in a row.</summary>
    private static string Tidy(string text, int at, string eol)
    {
        string blank = eol + eol;
        while (at >= eol.Length && at + eol.Length <= text.Length && string.CompareOrdinal(text, at, eol, 0, eol.Length) == 0
               && (text[..at].TrimEnd(' ').EndsWith("{" + eol, StringComparison.Ordinal) || text[..at].EndsWith(blank, StringComparison.Ordinal)))
            text = text.Remove(at, eol.Length);
        return text;
    }

    private static IEnumerable<string> Wrap(string note, int width)
    {
        var line = new StringBuilder();
        foreach (string word in (note ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    /// <summary>
    /// Drops the usings a part does not need: all unused ones in a new file, and in the original those that only the moved
    /// code needed. A namespace that is not available here is kept as long as any name in the file does not bind.
    /// </summary>
    private static void PruneUsings(Workspace workspace, string original, Dictionary<string, string> output)
    {
        SyntaxTree old = workspace.Trees.First(t => t.FilePath == original);
        HashSet<string> unusedBefore = Unused(workspace.Compilation, old).ToHashSet(StringComparer.Ordinal);
        CSharpParseOptions options = (CSharpParseOptions)old.Options;
        SyntaxTree[] trees = output.Select(o => CSharpSyntaxTree.ParseText(o.Value, options, o.Key)).ToArray();
        CSharpCompilation after = workspace.Compilation.RemoveSyntaxTrees(old).AddSyntaxTrees(trees);
        foreach (SyntaxTree tree in trees)
        {
            HashSet<string> drop = Unused(after, tree).ToHashSet(StringComparer.Ordinal);
            if (tree.FilePath == original) drop.ExceptWith(unusedBefore);
            if (drop.Count == 0) continue;
            IEnumerable<string> lines = output[tree.FilePath].Split('\n').Where(l => !drop.Contains(l.Trim()));
            output[tree.FilePath] = string.Join('\n', lines).TrimStart('\r', '\n');
        }
    }

    private static IEnumerable<string> Unused(CSharpCompilation compilation, SyntaxTree tree)
    {
        SemanticModel model = compilation.GetSemanticModel(tree);
        SyntaxNode root = tree.GetRoot();
        // An extension method on an outside type does not bind, so its using looks unused. Names that did not bind keep it.
        HashSet<string> unbound = root.DescendantNodes().OfType<SimpleNameSyntax>()
            .Where(n => n.Parent is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax && model.GetSymbolInfo(n).Symbol == null).Select(n => n.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        bool allBind = root.DescendantNodes(n => n is not UsingDirectiveSyntax).OfType<SimpleNameSyntax>()
            .All(n => n.Identifier.Text == "nameof" || model.GetSymbolInfo(n) is { } info && (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) is { Kind: not SymbolKind.ErrorType });
        if (allBind)
            foreach (UsingDirectiveSyntax directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                if (directive is { Alias: null, StaticKeyword.RawKind: 0 } && model.GetSymbolInfo(directive.Name!).Symbol is null) yield return directive.ToString();
        foreach (Diagnostic d in model.GetDiagnostics().Where(d => d.Id == "CS8019"))
        {
            if (root.FindNode(d.Location.SourceSpan) is not UsingDirectiveSyntax { Alias: null, StaticKeyword.RawKind: 0 } directive) continue;
            if (model.GetSymbolInfo(directive.Name!).Symbol is not INamespaceSymbol ns) continue;
            bool extends = ns.GetTypeMembers().Where(t => t.MightContainExtensionMethods).SelectMany(t => t.GetMembers()).Any(m => m is IMethodSymbol { IsExtensionMethod: true } && unbound.Contains(m.Name));
            if (!extends) yield return directive.ToString();
        }
    }

    private static void VerifySameShape(SyntaxTree before, Dictionary<string, string> after, CSharpParseOptions options)
    {
        SyntaxTree[] trees = after.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => CSharpSyntaxTree.ParseText(o.Value, options, o.Key)).ToArray();
        foreach (SyntaxTree tree in trees)
            if (tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } broken) throw new EngineException($"the split would not parse: {broken}");
        // Initialiser order may differ between files; the hazard check above already proved that harmless.
        static List<(string, string, string, string)> Keys(IReadOnlyList<SyntaxTree> t) =>
            Shape.Of(t).Where(p => !p.Kind.StartsWith("order-", StringComparison.Ordinal)).Select(p => p.Key).Order().ToList();
        List<(string, string, string, string)> a = Keys(new[] { before }), b = Keys(trees);
        if (!a.SequenceEqual(b)) throw new EngineException("the split would change the code: " + string.Join("; ", a.Except(b).Concat(b.Except(a)).Take(5)));
    }

    private static void Write(string path, string text, bool exists)
    {
        // Keep a byte-order mark where the original had one.
        bool bom = false;
        if (exists)
        {
            using FileStream stream = File.OpenRead(path);
            bom = stream.ReadByte() == 0xEF && stream.ReadByte() == 0xBB && stream.ReadByte() == 0xBF;
        }
        File.WriteAllText(path, text, new UTF8Encoding(bom));
    }
}
