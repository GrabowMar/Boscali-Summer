using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary>
/// <c>refs</c>: who mentions what, and how. Writes tab-separated rows:
/// <code>
/// F  file  path                                    a file, before the first row that names it
/// D  id  file  line  name                          a declaration that some row points at
/// R  kind  fromId  file  line  toId                a use of one of the mod's own symbols
/// X  kind  fromId  file  line  type  member        a use of something outside the mod (game, Unity, .NET)
/// </code>
/// <c>fromId</c> is the member the use sits in (0 = none). <c>--only-from</c> limits R and X rows to those files.
/// </summary>
internal static class ReferenceIndex
{
    public static int Run(Args args)
    {
        Workspace workspace = Workspace.Load(args);
        HashSet<string> only = args.Has("only-from") ? args.Lines("only-from").ToHashSet(StringComparer.Ordinal) : null;
        SyntaxTree[] trees = workspace.Trees.Where(t => only == null || only.Contains(t.FilePath)).ToArray();

        var declarations = new DeclarationMap();
        var rows = new List<Use>[trees.Length];
        Parallel.For(0, trees.Length, i =>
        {
            var walker = new UseWalker(workspace.Compilation.GetSemanticModel(trees[i], ignoreAccessibility: true), declarations);
            walker.Visit(trees[i].GetRoot());
            rows[i] = walker.Uses;
        });

        using TextWriter output = args.OpenOutput();
        var files = new Dictionary<string, int>(StringComparer.Ordinal);
        int FileId(string path)
        {
            if (files.TryGetValue(path, out int id)) return id;
            files[path] = id = files.Count + 1;
            output.WriteLine($"F\t{id}\t{path}");
            return id;
        }
        var ids = new Dictionary<Declaration, int>();
        int Id(Declaration d)
        {
            if (d == null) return 0;
            if (ids.TryGetValue(d, out int id)) return id;
            ids[d] = id = ids.Count + 1;
            output.WriteLine($"D\t{id}\t{FileId(d.Path)}\t{d.Line}\t{d.Name}");
            return id;
        }
        for (int i = 0; i < trees.Length; i++)
        {
            int file = FileId(trees[i].FilePath);
            foreach (Use use in rows[i].Distinct())
            {
                int from = Id(use.From), to = Id(use.To);
                output.WriteLine(to != 0
                    ? $"R\t{use.Kind}\t{from}\t{file}\t{use.Line}\t{to}"
                    : $"X\t{use.Kind}\t{from}\t{file}\t{use.Line}\t{use.ExternalType}\t{use.ExternalMember}");
            }
        }
        return 0;
    }
}

/// <summary>Where a symbol is declared. Partial types resolve to their main file: the shortest path, then ordinal order.</summary>
internal sealed record Declaration(string Path, int Line, string Name);

/// <summary>One mention of a symbol. Kinds are listed on <see cref="UseWalker"/>.</summary>
internal readonly record struct Use(char Kind, Declaration From, int Line, Declaration To, string ExternalType, string ExternalMember);

/// <summary>Symbol to declaration, cached: the same few thousand symbols are asked for hundreds of thousands of times.</summary>
internal sealed class DeclarationMap
{
    private readonly ConcurrentDictionary<ISymbol, Declaration> cache = new(SymbolEqualityComparer.Default);

    /// <summary>Null for locals, parameters, namespaces, compiler-made members and anything declared outside the sources.</summary>
    public Declaration Find(ISymbol symbol)
    {
        symbol = Canonical(symbol);
        return symbol == null ? null : cache.GetOrAdd(symbol, Locate);
    }

    public static ISymbol Canonical(ISymbol symbol)
    {
        switch (symbol)
        {
            case null or ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ILabelSymbol or ITypeParameterSymbol or INamespaceSymbol:
                return null;
            case IAliasSymbol alias:
                return Canonical(alias.Target);
            case IArrayTypeSymbol array:
                return Canonical(array.ElementType);
            case IPointerTypeSymbol pointer:
                return Canonical(pointer.PointedAtType);
            case IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction }:
                return null;
            case IMethodSymbol { AssociatedSymbol: { } associated }:
                return associated.OriginalDefinition;
            case IMethodSymbol method:
                method = method.ReducedFrom ?? method;
                if (method.MethodKind == MethodKind.DelegateInvoke) return method.ContainingType.OriginalDefinition;
                return method.OriginalDefinition.PartialDefinitionPart ?? method.OriginalDefinition;
            case INamedTypeSymbol { IsTupleType: true } or INamedTypeSymbol { IsAnonymousType: true }:
                return null;
            default:
                return symbol.ContainingType is { IsTupleType: true } or { IsAnonymousType: true } ? null : symbol.OriginalDefinition;
        }
    }

    private static Declaration Locate(ISymbol symbol)
    {
        SyntaxNode best = null;
        foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
        {
            SyntaxNode node = reference.GetSyntax();
            if (best == null || IsBefore(node.SyntaxTree.FilePath, best.SyntaxTree.FilePath)) best = node;
        }
        if (best == null) return null;
        SyntaxToken name = SyntaxHelp.NameToken(best);
        return name.IsKind(SyntaxKind.None) ? null : new Declaration(best.SyntaxTree.FilePath, SyntaxHelp.Line(name), name.Text);
    }

    private static bool IsBefore(string a, string b) => a.Length != b.Length ? a.Length < b.Length : string.CompareOrdinal(a, b) < 0;
}

/// <summary>
/// Collects uses from one file. Kinds: c call, g method as a value, r read, w write, u read and write, s event subscribe,
/// n construct, t type mention, b base type or interface, o nameof/typeof, a attribute, v overrides, i implements.
/// </summary>
internal sealed class UseWalker(SemanticModel model, DeclarationMap declarations) : CSharpSyntaxWalker
{
    private Declaration enclosing;
    private int naming; // inside nameof(...) or typeof(...)
    public List<Use> Uses { get; } = new();

    public override void VisitUsingDirective(UsingDirectiveSyntax node) { }

    public override void VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
    {
        foreach (MemberDeclarationSyntax member in node.Members) Visit(member);
    }

    public override void VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
    {
        foreach (MemberDeclarationSyntax member in node.Members) Visit(member);
    }

    public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
    {
        naming++;
        base.VisitTypeOfExpression(node);
        naming--;
    }

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        bool isNameof = node.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" };
        if (!isNameof)
        {
            base.VisitInvocationExpression(node);
            return;
        }
        naming++;
        Visit(node.ArgumentList);
        naming--;
    }

    public override void DefaultVisit(SyntaxNode node)
    {
        bool declares = node is MemberDeclarationSyntax and not (BaseNamespaceDeclarationSyntax or GlobalStatementSyntax)
            || node is VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax };
        if (!declares)
        {
            base.DefaultVisit(node);
            return;
        }
        Declaration outer = enclosing;
        SyntaxNode declared = node is BaseFieldDeclarationSyntax field ? field.Declaration.Variables[0] : node;
        ISymbol symbol = model.GetDeclaredSymbol(declared);
        enclosing = declarations.Find(symbol) ?? outer;
        AddInheritance(symbol, node);
        base.DefaultVisit(node);
        enclosing = outer;
    }

    public override void VisitIdentifierName(IdentifierNameSyntax node)
    {
        AddName(node);
        base.VisitIdentifierName(node);
    }

    public override void VisitGenericName(GenericNameSyntax node)
    {
        AddName(node);
        base.VisitGenericName(node);
    }

    public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        AddOwn('n', model.GetSymbolInfo(node), node.NewKeyword);
        base.VisitObjectCreationExpression(node);
    }

    public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
    {
        SymbolInfo info = model.GetSymbolInfo(node);
        AddOwn('n', info, node.NewKeyword);
        ISymbol constructor = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        Add('n', constructor?.ContainingType, node.NewKeyword);
        base.VisitImplicitObjectCreationExpression(node);
    }

    public override void VisitConstructorInitializer(ConstructorInitializerSyntax node)
    {
        AddOwn('n', model.GetSymbolInfo(node), node.ThisOrBaseKeyword);
        base.VisitConstructorInitializer(node);
    }

    public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
    {
        AddOwn(AccessKind(node), model.GetSymbolInfo(node), node.ArgumentList.OpenBracketToken);
        base.VisitElementAccessExpression(node);
    }

    private void AddInheritance(ISymbol symbol, SyntaxNode node)
    {
        ISymbol overridden = symbol switch
        {
            IMethodSymbol m => m.OverriddenMethod,
            IPropertySymbol p => p.OverriddenProperty,
            IEventSymbol e => e.OverriddenEvent,
            _ => null,
        };
        if (overridden != null) Add('v', overridden, SyntaxHelp.NameToken(node));

        if (symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type) return;
        foreach (INamedTypeSymbol contract in type.AllInterfaces)
        {
            if (declarations.Find(contract) == null) continue;
            foreach (ISymbol member in contract.GetMembers())
            {
                if (type.FindImplementationForInterfaceMember(member) is not { } implementation) continue;
                if (!SymbolEqualityComparer.Default.Equals(implementation.ContainingType, type)) continue;
                Declaration from = declarations.Find(implementation), to = declarations.Find(member);
                // Each partial part visits the same type; the part that holds the member reports it.
                if (from == null || to == null || from.Path != node.SyntaxTree.FilePath) continue;
                Uses.Add(new Use('i', from, from.Line, to, null, null));
            }
        }
    }

    private void AddName(SimpleNameSyntax node)
    {
        if (node.IsVar || node.Parent is NameColonSyntax or NameEqualsSyntax { Parent: AnonymousObjectMemberDeclaratorSyntax }) return;
        SymbolInfo info = model.GetSymbolInfo(node);
        ISymbol symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        switch (symbol)
        {
            case ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ILabelSymbol or ITypeParameterSymbol or INamespaceSymbol:
                return;
            case IMethodSymbol { MethodKind: MethodKind.LocalFunction }:
                return;
        }
        // An attribute's name binds to its constructor; the class is what people search for.
        if (node.Parent is AttributeSyntax && symbol is IMethodSymbol { ContainingType: { } attribute }) symbol = attribute;

        char kind = naming > 0 ? 'o' : KindOf(node, symbol);
        if (declarations.Find(symbol) != null)
        {
            Add(kind, symbol, node.Identifier);
            return;
        }
        (string type, string member) = External(node, symbol);
        if (type.Length == 0 && member.Length == 0) return;
        Uses.Add(new Use(kind, enclosing, SyntaxHelp.Line(node.Identifier), null, type, member));
    }

    private void AddOwn(char kind, SymbolInfo info, SyntaxToken at) => Add(kind, info.Symbol ?? info.CandidateSymbols.FirstOrDefault(), at);

    private void Add(char kind, ISymbol symbol, SyntaxToken at)
    {
        Declaration to = declarations.Find(symbol);
        if (to != null) Uses.Add(new Use(kind, enclosing, SyntaxHelp.Line(at), to, null, null));
    }

    /// <summary>The outermost expression that this name completes: <c>a.b.Name</c> for <c>Name</c>.</summary>
    private static SyntaxNode Completed(SyntaxNode node)
    {
        while (true)
        {
            switch (node.Parent)
            {
                case MemberAccessExpressionSyntax m when m.Name == node: node = m; continue;
                case MemberBindingExpressionSyntax b when b.Name == node: node = b; continue;
                case QualifiedNameSyntax q when q.Right == node: node = q; continue;
                case AliasQualifiedNameSyntax a when a.Name == node: node = a; continue;
                case ParenthesizedExpressionSyntax p: node = p; continue;
                case PostfixUnaryExpressionSyntax u when u.IsKind(SyntaxKind.SuppressNullableWarningExpression): node = u; continue;
                default: return node;
            }
        }
    }

    private static char KindOf(SimpleNameSyntax name, ISymbol symbol)
    {
        SyntaxNode whole = Completed(name);
        if (whole.Parent is InvocationExpressionSyntax call && call.Expression == whole) return symbol is IFieldSymbol or IPropertySymbol ? 'r' : 'c';
        if (symbol is IMethodSymbol) return 'g';
        if (symbol is ITypeSymbol || symbol == null && whole is TypeSyntax && SyntaxFacts.IsInTypeOnlyContext((ExpressionSyntax)whole))
        {
            return whole.Parent switch
            {
                BaseTypeSyntax => 'b',
                ObjectCreationExpressionSyntax => 'n',
                AttributeSyntax => 'a',
                _ => 't',
            };
        }
        char access = AccessKind(whole);
        return access == 'u' && symbol is IEventSymbol ? 's' : access;
    }

    private static char AccessKind(SyntaxNode expression)
    {
        switch (expression.Parent)
        {
            case AssignmentExpressionSyntax a when a.Left == expression:
                if (a.IsKind(SyntaxKind.SimpleAssignmentExpression)) return 'w';
                // "+=" with a function on the right subscribes, whether or not the event itself could be bound.
                return a.Right is AnonymousFunctionExpressionSyntax ? 's' : 'u';
            case PostfixUnaryExpressionSyntax: return 'u';
            case PrefixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.PreIncrementExpression) || p.IsKind(SyntaxKind.PreDecrementExpression): return 'u';
            case ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword }: return 'w';
            case ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword }: return 'u';
            case RefExpressionSyntax: return 'u';
            case ArgumentSyntax { Parent: TupleExpressionSyntax { Parent: AssignmentExpressionSyntax t } tuple } when t.Left == tuple: return 'w';
            default: return 'r';
        }
    }

    /// <summary>Best names for something outside the sources, from the bound symbol or, when nothing bound, from the text.</summary>
    private (string Type, string Member) External(SimpleNameSyntax node, ISymbol symbol)
    {
        string name = node.Identifier.Text;
        switch (symbol)
        {
            case ITypeSymbol: return (name, "");
            case { ContainingType: { } container }: return (container.Name, name);
        }
        ExpressionSyntax receiver = node.Parent switch
        {
            MemberAccessExpressionSyntax m when m.Name == node => m.Expression,
            MemberBindingExpressionSyntax b when b.Name == node => b.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
            _ => null,
        };
        if (receiver != null)
        {
            string type = model.GetTypeInfo(receiver).Type?.Name;
            if (string.IsNullOrEmpty(type) && receiver is SimpleNameSyntax simple && char.IsUpper(simple.Identifier.Text[0])) type = simple.Identifier.Text;
            if (string.IsNullOrEmpty(type) && receiver is MemberAccessExpressionSyntax inner && char.IsUpper(inner.Name.Identifier.Text[0])) type = inner.Name.Identifier.Text;
            return (string.IsNullOrEmpty(type) ? "?" : type, name);
        }
        if (Completed(node) is TypeSyntax whole && SyntaxFacts.IsInTypeOnlyContext(whole))
        {
            // The left half of a qualified name is a namespace or an outer type; the right half is the interesting one.
            return node.Parent is QualifiedNameSyntax q && q.Left == node ? ("", "") : (name, "");
        }
        // A bare name used as a receiver (GameManager.x) is a type; anything else is a member inherited from outside.
        return char.IsUpper(name[0]) && node.Parent is MemberAccessExpressionSyntax ? (name, "") : ("?", name);
    }
}
