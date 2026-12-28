using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary>
/// The declarations an edit renamed, moved or removed. Without the game's assemblies an unknown name usually means a game
/// type; one that could be seen here until the edit means a use that stayed behind.
/// <c>--gone-from</c> holds one per line: <c>namespace  owner  name</c>, the owner empty for a top-level type.
/// </summary>
internal sealed class Gone
{
    private readonly ILookup<string, string> types;   // name -> the namespaces it stood in
    private readonly ILookup<string, string> members; // name -> the types that had it, nested types included
    private readonly HashSet<string> everywhere;
    private readonly ConcurrentDictionary<SyntaxTree, HashSet<string>> seen = new();

    public Gone(Workspace workspace, Args args)
    {
        string[][] rows = args.Has("gone-from") ? args.Lines("gone-from").Select(l => l.Split('\t')).ToArray() : Array.Empty<string[]>();
        types = rows.Where(r => r[1].Length == 0).ToLookup(r => r[2], r => r[0], StringComparer.Ordinal);
        members = rows.Where(r => r[1].Length > 0).ToLookup(r => r[2], r => r[1], StringComparer.Ordinal);
        everywhere = rows.Length == 0 ? new() : workspace.Trees.SelectMany(t => ((CompilationUnitSyntax)t.GetRoot()).Usings).Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).Select(u => u.Name?.ToString() ?? "").ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether this unresolved name is one the edit took away from a place this code could see.</summary>
    public bool Left(SyntaxNode node, string name, SemanticModel model)
    {
        if (types.Contains(name) && (types[name].Any(Sees(node.SyntaxTree).Contains) || node.AncestorsAndSelf().OfType<QualifiedNameSyntax>().Any(q => types[name].Contains(q.Left.ToString())))) return true;
        if (!members.Contains(name)) return false;
        ExpressionSyntax receiver = node.AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault(e => e is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or QualifiedNameSyntax) switch
        {
            MemberAccessExpressionSyntax m when m.Name.Identifier.Text == name => m.Expression,
            MemberBindingExpressionSyntax b when b.Name.Identifier.Text == name => b.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
            QualifiedNameSyntax q when q.Right.Identifier.Text == name => q.Left,
            _ => null,
        };
        IEnumerable<ITypeSymbol> owners = receiver != null
            ? new[] { model.GetTypeInfo(receiver).Type ?? model.GetSymbolInfo(receiver).Symbol as ITypeSymbol }
            : node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Select(t => (ITypeSymbol)model.GetDeclaredSymbol(t));
        return owners.SelectMany(Chain).Any(t => members[name].Contains(t.Name));
    }

    private static IEnumerable<ITypeSymbol> Chain(ITypeSymbol type)
    {
        for (; type != null; type = type.BaseType) yield return type;
    }

    /// <summary>The namespaces a file can name types from without writing them out.</summary>
    private HashSet<string> Sees(SyntaxTree tree) => seen.GetOrAdd(tree, _ =>
    {
        SyntaxNode root = tree.GetRoot();
        var found = new HashSet<string>(everywhere, StringComparer.Ordinal) { "" };
        found.UnionWith(root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().Where(u => u.Alias == null).Select(u => u.Name?.ToString() ?? ""));
        foreach (BaseNamespaceDeclarationSyntax n in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseNamespaceDeclarationSyntax>())
            for (string name = n.Name.ToString(); name.Length > 0; name = name.Contains('.') ? name[..name.LastIndexOf('.')] : "") found.Add(name);
        return found;
    });
}
