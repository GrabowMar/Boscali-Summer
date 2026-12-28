using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary>
/// <c>rename</c>: renames one declaration with everything that binds to it, including overrides, interface members and
/// constructors. Same-name mentions it could not bind (the receiver is a game type) and string literals that hold the
/// name are listed for a person to judge, never edited. Rows: <c>edit|unbound|string  path  line  text</c>.
/// </summary>
internal static class Renamer
{
    public static int Run(Args args)
    {
        Workspace workspace = Workspace.Load(args);
        string path = args.Require("path"), to = args.Require("to");
        int line = int.Parse(args.Require("line"));
        if (!SyntaxFacts.IsValidIdentifier(to) || SyntaxFacts.GetKeywordKind(to) != SyntaxKind.None) throw new EngineException($"'{to}' is not a usable name");

        SyntaxTree home = workspace.Trees.FirstOrDefault(t => t.FilePath == path) ?? throw new EngineException($"{path} is not in the compilation");
        ISymbol target = Declared(workspace, home, line, args.Get("name"));
        string from = target.Name;
        if (from == to) throw new EngineException("the names are the same");
        if (target.ContainingType is { } owner && owner.GetMembers(to).Any(m => target is not IMethodSymbol || m is not IMethodSymbol))
            throw new EngineException($"{owner.Name} already has a member {to}");
        if (target is INamedTypeSymbol type && type.ContainingNamespace.GetTypeMembers(to).Any()) throw new EngineException($"{type.ContainingNamespace} already has a type {to}");
        HashSet<ISymbol> family = Family(workspace.Compilation, target);

        var rows = new ConcurrentBag<(string Kind, string Path, int Line, string Text)>();
        var edits = new ConcurrentDictionary<string, List<int>>(StringComparer.Ordinal);
        Parallel.ForEach(workspace.Trees, tree =>
        {
            string text = tree.GetText().ToString();
            if (!text.Contains(from, StringComparison.Ordinal)) return;
            SemanticModel model = workspace.Compilation.GetSemanticModel(tree, ignoreAccessibility: true);
            var starts = new List<int>();
            foreach (SyntaxToken token in tree.GetRoot().DescendantTokens(descendIntoTrivia: true))
            {
                string source = tree.GetText().Lines.GetLineFromPosition(token.SpanStart).ToString().Trim();
                if (token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    if (NamesIt(token.ValueText, from)) rows.Add(("string", tree.FilePath, SyntaxHelp.Line(token), source));
                    continue;
                }
                if (!token.IsKind(SyntaxKind.IdentifierToken) || token.ValueText != from) continue;
                switch (Binds(model, token, family))
                {
                    case true:
                        starts.Add(token.Span.Start);
                        rows.Add(("edit", tree.FilePath, SyntaxHelp.Line(token), source));
                        break;
                    case null:
                        rows.Add(("unbound", tree.FilePath, SyntaxHelp.Line(token), source));
                        break;
                }
            }
            if (starts.Count > 0) edits[tree.FilePath] = starts;
        });

        if (!args.Has("dry-run")) foreach ((string file, List<int> starts) in edits) Apply(Path.Combine(workspace.Root, file), starts, from, to);
        using TextWriter output = args.OpenOutput();
        foreach (var row in rows.OrderBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.Path, StringComparer.Ordinal).ThenBy(r => r.Line))
            output.WriteLine($"{row.Kind}\t{row.Path}\t{row.Line}\t{SyntaxHelp.Cell(row.Text)}");
        return 0;
    }

    private static ISymbol Declared(Workspace workspace, SyntaxTree tree, int line, string name)
    {
        SemanticModel model = workspace.Compilation.GetSemanticModel(tree, ignoreAccessibility: true);
        foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
        {
            if (node is not (MemberDeclarationSyntax or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax }) || node is BaseFieldDeclarationSyntax) continue;
            SyntaxToken token = SyntaxHelp.NameToken(node);
            if (token.IsKind(SyntaxKind.None) || SyntaxHelp.Line(token) != line || name != null && token.Text != name) continue;
            ISymbol symbol = model.GetDeclaredSymbol(node);
            if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor } c) return c.ContainingType;
            if (symbol != null) return symbol;
        }
        throw new EngineException($"no declaration at {tree.FilePath}:{line}" + (name == null ? "" : $" named {name}"));
    }

    /// <summary>The symbol with every override and interface member that must keep the same name.</summary>
    private static HashSet<ISymbol> Family(CSharpCompilation compilation, ISymbol target)
    {
        var family = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { target.OriginalDefinition };
        if (target is not (IMethodSymbol or IPropertySymbol or IEventSymbol)) return family;

        var links = new List<(ISymbol, ISymbol)>();
        foreach (INamedTypeSymbol type in AllTypes(compilation.Assembly.GlobalNamespace))
        {
            foreach (ISymbol member in type.GetMembers(target.Name))
            {
                ISymbol overridden = member switch { IMethodSymbol m => m.OverriddenMethod, IPropertySymbol p => p.OverriddenProperty, IEventSymbol e => e.OverriddenEvent, _ => null };
                if (overridden != null) links.Add((member.OriginalDefinition, overridden.OriginalDefinition));
            }
            foreach (INamedTypeSymbol contract in type.AllInterfaces)
                foreach (ISymbol member in contract.GetMembers(target.Name))
                    if (type.FindImplementationForInterfaceMember(member) is { } implementation) links.Add((implementation.OriginalDefinition, member.OriginalDefinition));
        }
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach ((ISymbol a, ISymbol b) in links) if (family.Contains(a) != family.Contains(b)) grew |= family.Add(a) | family.Add(b);
        }
        if (family.FirstOrDefault(s => !s.Locations.Any(l => l.IsInSource)) is { } outside)
            throw new EngineException($"{target.Name} overrides or implements {outside.ContainingType}.{outside.Name}, which is not in this repo");
        return family;
    }

    private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceOrTypeSymbol container)
    {
        foreach (ISymbol member in container.GetMembers())
        {
            if (member is INamespaceSymbol ns) foreach (INamedTypeSymbol t in AllTypes(ns)) yield return t;
            else if (member is INamedTypeSymbol type)
            {
                yield return type;
                foreach (INamedTypeSymbol nested in AllTypes(type)) yield return nested;
            }
        }
    }

    /// <summary>True: this token is the symbol. False: something else with the same name. Null: nothing bound.</summary>
    private static bool? Binds(SemanticModel model, SyntaxToken token, HashSet<ISymbol> family)
    {
        SyntaxNode node = token.Parent;
        if (node != null && SyntaxHelp.NameToken(node) == token)
        {
            ISymbol declared = model.GetDeclaredSymbol(node);
            if (declared is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor } c) declared = c.ContainingType;
            return declared != null && family.Contains(declared.OriginalDefinition);
        }
        if (node is not SimpleNameSyntax name) return false; // a local, a parameter, a label: declared here, not ours
        SymbolInfo info = name.FirstAncestorOrSelf<CrefSyntax>() is { } cref && cref.ToString().EndsWith(token.Text, StringComparison.Ordinal) ? model.GetSymbolInfo(cref) : model.GetSymbolInfo(name);
        ImmutableSymbols symbols = new(info);
        if (symbols.None) return name.Parent is NameColonSyntax or NameEqualsSyntax || OnOutsideType(model, name) ? false : null;
        return symbols.Any(s => family.Contains(DeclarationMap.Canonical(s) ?? s)
            || s is IMethodSymbol { MethodKind: MethodKind.Constructor } c && family.Contains(c.ContainingType.OriginalDefinition));
    }

    /// <summary>True when the receiver's type is known by name and is not one of ours: <c>renderTexture.Release()</c>.</summary>
    private static bool OnOutsideType(SemanticModel model, SimpleNameSyntax name)
    {
        ExpressionSyntax receiver = name.Parent switch
        {
            MemberAccessExpressionSyntax m when m.Name == name => m.Expression,
            MemberBindingExpressionSyntax b when b.Name == name => b.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
            _ => null,
        };
        return receiver != null && model.GetTypeInfo(receiver).Type is IErrorTypeSymbol { Name.Length: > 0 };
    }

    private readonly struct ImmutableSymbols(SymbolInfo info)
    {
        private readonly ISymbol[] all = info.Symbol != null ? new[] { info.Symbol } : info.CandidateSymbols.ToArray();
        public bool None => all.Length == 0;
        public bool Any(Func<ISymbol, bool> test) => all.Any(test);
    }

    /// <summary>
    /// A string that may name the symbol, for reflection or a log: the whole string is the name, bare or qualified, or the
    /// name is a compound such as <c>TryPlaceCard</c> that prose would not contain by chance.
    /// </summary>
    private static bool NamesIt(string text, string word) =>
        text == word || text.EndsWith("." + word, StringComparison.Ordinal) || text.EndsWith(":" + word, StringComparison.Ordinal)
        || word.Skip(1).Any(char.IsUpper) && HoldsWord(text, word);

    private static bool HoldsWord(string text, string word)
    {
        for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
        {
            bool left = i == 0 || !SyntaxFacts.IsIdentifierPartCharacter(text[i - 1]);
            bool right = i + word.Length == text.Length || !SyntaxFacts.IsIdentifierPartCharacter(text[i + word.Length]);
            if (left && right) return true;
        }
        return false;
    }

    private static void Apply(string file, List<int> starts, string from, string to)
    {
        byte[] bytes = File.ReadAllBytes(file);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new StringBuilder(File.ReadAllText(file));
        foreach (int start in starts.OrderByDescending(s => s)) text.Remove(start, from.Length).Insert(start, to);
        File.WriteAllText(file, text.ToString(), new UTF8Encoding(bom));
    }
}
