using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Boscali.Engine;

/// <summary>
/// The sources as one compilation. Missing assemblies (the game's, Unity's) leave error types, which is fine: the mod's
/// own symbols still bind, and every consumer here treats an unresolved name as "outside the mod", never as a failure.
/// </summary>
internal sealed class Workspace
{
    private static readonly string[] DefaultDefines = { "TRACE", "RELEASE", "NETSTANDARD", "NETSTANDARD2_1", "NETSTANDARD2_1_OR_GREATER" };

    public string Root { get; private init; }
    public IReadOnlyList<SyntaxTree> Trees { get; private init; }
    public CSharpCompilation Compilation { get; private init; }

    public static Workspace Load(Args args)
    {
        string root = Path.GetFullPath(args.Require("root"));
        string[] files = args.Lines("files-from");
        Array.Sort(files, StringComparer.Ordinal);
        CSharpParseOptions options = ParseOptions(args);

        var trees = new SyntaxTree[files.Length];
        Parallel.For(0, files.Length, i => trees[i] = Parse(root, files[i], options));

        var compilation = CSharpCompilation.Create(
            "BoscaliSummer",
            trees,
            References(args.All("ref"), args.All("publicize").ToHashSet(StringComparer.OrdinalIgnoreCase)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, concurrentBuild: true));
        return new Workspace { Root = root, Trees = trees, Compilation = compilation };
    }

    public static CSharpParseOptions ParseOptions(Args args) => new(
        LanguageVersion.CSharp12, DocumentationMode.Parse, SourceCodeKind.Regular, DefaultDefines.Concat(args.All("define")));

    public static SyntaxTree Parse(string root, string relative, CSharpParseOptions options) =>
        CSharpSyntaxTree.ParseText(SourceText.From(File.ReadAllText(Path.Combine(root, relative))), options, relative);

    private static List<MetadataReference> References(IEnumerable<string> paths, HashSet<string> publicized)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<MetadataReference>();
        foreach (string path in paths)
        {
            IEnumerable<string> dlls = Directory.Exists(path) ? Directory.GetFiles(path, "*.dll").OrderBy(p => p, StringComparer.Ordinal) : new[] { path };
            foreach (string dll in dlls)
            {
                // The first path that provides an assembly wins, so callers list the most exact reference first.
                if (!seen.Add(Path.GetFileName(dll)) || !IsManaged(dll)) continue;
                result.Add(publicized.Contains(Path.GetFileNameWithoutExtension(dll)) ? MetadataReference.CreateFromImage(Publicize(File.ReadAllBytes(dll)), filePath: dll) : MetadataReference.CreateFromFile(dll));
            }
        }
        if (result.Count == 0) throw new EngineException("no reference assemblies given (--ref)");
        return result;
    }

    /// <summary>
    /// Makes every type, method and field of an assembly public, the way the mod's build does for the game's code. Only
    /// the access bits change. The field behind an event stays private: it shares the event's name.
    /// </summary>
    private static byte[] Publicize(byte[] image)
    {
        using var pe = new PEReader(ImmutableArray.Create(image));
        MetadataReader reader = pe.GetMetadataReader();
        int metadata = pe.PEHeaders.MetadataStartOffset;
        int Row(TableIndex table, int number) => metadata + reader.GetTableMetadataOffset(table) + (number - 1) * reader.GetTableRowSize(table);

        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            int flags = Row(TableIndex.TypeDef, MetadataTokens.GetRowNumber(handle));
            image[flags] = (byte)(image[flags] & ~7 | (type.IsNested ? 2 : 1));
            HashSet<string> events = type.GetEvents().Select(e => reader.GetString(reader.GetEventDefinition(e).Name)).ToHashSet(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle field in type.GetFields())
            {
                if (events.Contains(reader.GetString(reader.GetFieldDefinition(field).Name))) continue;
                int at = Row(TableIndex.Field, MetadataTokens.GetRowNumber(field));
                image[at] = (byte)(image[at] & ~7 | 6);
            }
            foreach (MethodDefinitionHandle method in type.GetMethods())
            {
                int at = Row(TableIndex.MethodDef, MetadataTokens.GetRowNumber(method)) + 6; // after RVA and ImplFlags
                image[at] = (byte)(image[at] & ~7 | 6);
            }
        }
        return image;
    }

    private static bool IsManaged(string dll)
    {
        try
        {
            AssemblyName.GetAssemblyName(dll);
            return true;
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException)
        {
            return false;
        }
    }
}

/// <summary>Small syntax helpers every command shares.</summary>
internal static class SyntaxHelp
{
    /// <summary>1-based line of a token, the way editors and bs.py count.</summary>
    public static int Line(SyntaxToken token) => token.SyntaxTree.GetLineSpan(token.Span).StartLinePosition.Line + 1;

    /// <summary>The token that names a declaration; <c>default</c> when the node declares nothing by name.</summary>
    public static SyntaxToken NameToken(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax t => t.Identifier,
        DelegateDeclarationSyntax d => d.Identifier,
        EnumMemberDeclarationSyntax e => e.Identifier,
        MethodDeclarationSyntax m => m.Identifier,
        ConstructorDeclarationSyntax c => c.Identifier,
        DestructorDeclarationSyntax d => d.Identifier,
        PropertyDeclarationSyntax p => p.Identifier,
        EventDeclarationSyntax e => e.Identifier,
        IndexerDeclarationSyntax i => i.ThisKeyword,
        OperatorDeclarationSyntax o => o.OperatorToken,
        ConversionOperatorDeclarationSyntax c => c.Type.GetFirstToken(),
        VariableDeclaratorSyntax v => v.Identifier,
        BaseFieldDeclarationSyntax f => f.Declaration.Variables[0].Identifier,
        _ => default,
    };

    /// <summary>Namespace, containing types and own name of a type declaration, with generic arity: <c>N.Outer.Inner`1</c>.</summary>
    public static string TypeName(MemberDeclarationSyntax type)
    {
        var parts = new List<string>();
        for (SyntaxNode node = type; node != null; node = node.Parent)
        {
            switch (node)
            {
                case TypeDeclarationSyntax t: parts.Add(t.Identifier.Text + Arity(t.TypeParameterList)); break;
                case BaseTypeDeclarationSyntax b: parts.Add(b.Identifier.Text); break;
                case DelegateDeclarationSyntax d: parts.Add(d.Identifier.Text + Arity(d.TypeParameterList)); break;
                case BaseNamespaceDeclarationSyntax n: parts.Add(n.Name.ToString()); break;
            }
        }
        parts.Reverse();
        return string.Join('.', parts);

        static string Arity(TypeParameterListSyntax list) => list == null ? "" : "`" + list.Parameters.Count;
    }

    /// <summary>One field of a tab-separated row.</summary>
    public static string Cell(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
