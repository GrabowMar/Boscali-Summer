using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary>One fact about the code that must survive a refactor: a member, a type's header, an initialiser order.</summary>
internal sealed record Piece(string Type, string Kind, string Name, string Hash, string Path, int Line)
{
    /// <summary>Identity without position, so a piece that only moved compares equal.</summary>
    public (string, string, string, string) Key => (Type, Kind, Name, Hash);
}

/// <summary>
/// <c>shape</c>: a fingerprint of the code that ignores comments, white space and which file a member sits in. Two trees
/// with the same shape hold the same program text, so a split or a comment pass can be proven, not reviewed line by line.
/// </summary>
internal static class Shape
{
    public static int Run(Args args)
    {
        string root = args.Require("root");
        string[] files = args.Lines("files-from");
        Array.Sort(files, StringComparer.Ordinal);
        CSharpParseOptions options = Workspace.ParseOptions(args);
        var trees = new SyntaxTree[files.Length];
        Parallel.For(0, files.Length, i => trees[i] = Workspace.Parse(root, files[i], options));

        using TextWriter output = args.OpenOutput();
        foreach (Piece p in Of(trees)) output.WriteLine($"{p.Type}\t{p.Kind}\t{SyntaxHelp.Cell(p.Name)}\t{p.Hash}\t{p.Path}\t{p.Line}");
        return 0;
    }

    /// <summary>All pieces. Trees must come in compile order (ordinal path order), which decides the initialiser order.</summary>
    public static List<Piece> Of(IReadOnlyList<SyntaxTree> trees)
    {
        var pieces = new List<Piece>();
        var initialisers = new SortedDictionary<string, (List<string> Statics, List<string> Instances, List<string> Layout, string Path, int Line)>(StringComparer.Ordinal);
        foreach (SyntaxTree tree in trees)
        {
            var unit = (CompilationUnitSyntax)tree.GetRoot();
            foreach (AttributeListSyntax list in unit.AttributeLists) pieces.Add(new Piece("", "assembly-attribute", "", Hash(list), tree.FilePath, SyntaxHelp.Line(list.OpenBracketToken)));
            foreach (MemberDeclarationSyntax type in unit.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
                         .OfType<MemberDeclarationSyntax>().Where(m => m is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
                AddType(type, pieces, initialisers);
        }
        // Parts of one type may repeat its header; the repeats carry no information.
        pieces = pieces.Where(p => !p.Kind.StartsWith("header", StringComparison.Ordinal))
            .Concat(pieces.Where(p => p.Kind.StartsWith("header", StringComparison.Ordinal)).DistinctBy(p => p.Key)).ToList();
        foreach ((string type, var order) in initialisers)
        {
            if (order.Statics.Count > 1) pieces.Add(new Piece(type, "order-static", string.Join(' ', order.Statics), "", order.Path, order.Line));
            if (order.Instances.Count > 1) pieces.Add(new Piece(type, "order-instance", string.Join(' ', order.Instances), "", order.Path, order.Line));
            if (order.Layout.Count > 1) pieces.Add(new Piece(type, "layout", string.Join(' ', order.Layout), "", order.Path, order.Line));
        }
        return pieces;
    }

    private static void AddType(
        MemberDeclarationSyntax declaration,
        List<Piece> pieces,
        SortedDictionary<string, (List<string>, List<string>, List<string>, string, int)> initialisers)
    {
        string name = SyntaxHelp.TypeName(declaration), path = declaration.SyntaxTree.FilePath;
        int line = SyntaxHelp.Line(SyntaxHelp.NameToken(declaration));
        if (declaration is not TypeDeclarationSyntax type)
        {
            pieces.Add(new Piece(name, declaration is EnumDeclarationSyntax ? "enum" : "delegate", "", Hash(declaration), path, line));
            return;
        }

        string modifiers = string.Join(' ', type.Modifiers.Where(m => !m.IsKind(SyntaxKind.PartialKeyword)).Select(m => m.Text).Append(type.Keyword.Text));
        pieces.Add(new Piece(name, "header", modifiers + type.TypeParameterList, "", path, line));
        foreach (AttributeListSyntax list in type.AttributeLists) pieces.Add(new Piece(name, "header-attribute", list.ToString(), "", path, line));
        foreach (BaseTypeSyntax b in type.BaseList?.Types ?? default) pieces.Add(new Piece(name, "header-base", b.ToString(), "", path, line));
        foreach (TypeParameterConstraintClauseSyntax c in type.ConstraintClauses) pieces.Add(new Piece(name, "header-constraint", c.ToString(), "", path, line));
        if (type.ParameterList != null) pieces.Add(new Piece(name, "member", "primary constructor", Hash(type.ParameterList), path, line));

        if (!initialisers.TryGetValue(name, out var order)) initialisers[name] = order = (new(), new(), new(), path, line);
        foreach (MemberDeclarationSyntax member in type.Members)
        {
            if (member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) continue; // listed under their own names
            string memberName = member is BaseFieldDeclarationSyntax f ? string.Join(' ', f.Declaration.Variables.Select(v => v.Identifier.Text)) : SyntaxHelp.NameToken(member).Text;
            pieces.Add(new Piece(name, "member", memberName, Hash(member), path, SyntaxHelp.Line(SyntaxHelp.NameToken(member))));
            bool isStatic = member.Modifiers.Any(SyntaxKind.StaticKeyword), isConst = member.Modifiers.Any(SyntaxKind.ConstKeyword);
            if (isConst) continue;
            if (Initialised(member)) (isStatic ? order.Item1 : order.Item2).Add(memberName);
            if (type is StructDeclarationSyntax && !isStatic && member is FieldDeclarationSyntax) order.Item3.Add(memberName);
        }
    }

    /// <summary>True for a field or auto-property whose value is computed when the type or object is created.</summary>
    public static bool Initialised(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax f => f.Declaration.Variables.Any(v => v.Initializer != null),
        PropertyDeclarationSyntax p => p.Initializer != null,
        _ => false,
    };

    private static string Hash(SyntaxNode node)
    {
        var text = new StringBuilder();
        foreach (SyntaxToken token in node.DescendantTokens()) text.Append(token.Text).Append(' ');
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text.ToString())), 0, 8);
    }
}
