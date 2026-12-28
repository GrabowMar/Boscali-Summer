using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary>
/// <c>check</c>: compiler errors that the mod itself caused. Without the game's assemblies most errors only say that an
/// outside type is missing; <see cref="Judge"/> tells those apart. Rows: <c>verdict  id  path  line  message</c>, with
/// <c>error</c>, <c>warning</c> (changed files only) or <c>first-use</c>: a name no unchanged file uses, so either a typo or
/// the first mention of a game member. Id <c>member</c> marks those the compiler itself is silent about.
/// <c>--changed-from</c> lists the edited files, <c>--known-from</c> names those files used before the edit,
/// <c>--gone-from</c> what the edit took away (see <see cref="Gone"/>), and <c>--only-from</c> the files to look at.
/// </summary>
internal static class Checker
{
    /// <summary>Warnings that missing assemblies cause: a field that only the game assigns looks unassigned.</summary>
    private static readonly HashSet<string> UnreliableWarnings = new(StringComparer.Ordinal) { "CS0649", "CS0169", "CS0067", "CS8321", "CS1701", "CS1702", "CS8019" };

    public static int Run(Args args)
    {
        Workspace workspace = Workspace.Load(args);
        HashSet<string> changed = args.Has("changed-from") ? args.Lines("changed-from").ToHashSet(StringComparer.Ordinal) : new(StringComparer.Ordinal);
        HashSet<string> only = args.Has("only-from") ? args.Lines("only-from").ToHashSet(StringComparer.Ordinal) : null;

        SyntaxTree[] trees = workspace.Trees.Where(t => only == null || only.Contains(t.FilePath)).ToArray();
        // Asking for everything at once is faster than file by file; for a few files it is the other way round.
        ILookup<SyntaxTree, Diagnostic> all = only == null ? workspace.Compilation.GetDiagnostics().Where(d => d.Location.IsInSource).ToLookup(d => d.Location.SourceTree) : null;
        var found = new ConcurrentBag<Finding>();
        var gone = new Gone(workspace, args);
        Parallel.ForEach(trees, tree =>
        {
            SemanticModel model = workspace.Compilation.GetSemanticModel(tree);
            var judge = new Judge(model);
            if (changed.Contains(tree.FilePath)) foreach (Finding f in OutsideMembers(tree, model, judge, gone)) found.Add(f);
            foreach ((SyntaxNode call, string message) in judge.SilentCalls(tree.GetRoot())) found.Add(new Finding("error", "call", tree.FilePath, SyntaxHelp.Line(call.GetFirstToken()), message, null));
            foreach (Diagnostic d in all?[tree] ?? model.GetDiagnostics())
            {
                if (d.Severity == DiagnosticSeverity.Warning)
                {
                    if (changed.Contains(tree.FilePath) && !UnreliableWarnings.Contains(d.Id)) found.Add(Finding.Of("warning", d, null));
                    continue;
                }
                if (d.Severity != DiagnosticSeverity.Error) continue;
                (bool ours, string outsideName) = judge.Decide(d);
                if (ours || outsideName != null && gone.Left(tree.GetRoot().FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true), outsideName, model)) found.Add(Finding.Of("error", d, null));
                else if (outsideName != null && changed.Contains(tree.FilePath)) found.Add(Finding.Of("first-use", d, outsideName));
            }
        });

        // A name that some unchanged file already uses without resolving it is a known outside name.
        HashSet<string> asked = found.Where(f => f.Verdict == "first-use").Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        HashSet<string> declared = asked.Count == 0 ? new() : DeclaredTypeNames(workspace);
        // The mod's own type names stay in question: one that no longer resolves has lost its using.
        HashSet<string> before = args.Has("known-from") ? args.Lines("known-from").ToHashSet(StringComparer.Ordinal) : new(StringComparer.Ordinal);
        asked.ExceptWith(before.Where(n => !declared.Contains(n)));
        HashSet<string> known = KnownOutsideNames(workspace, changed, asked);

        using TextWriter output = args.OpenOutput();
        foreach (Finding f in found.Where(f => f.Verdict != "first-use" || asked.Contains(f.Name) && !known.Contains(f.Name) && !(f.Id == "member" && before.Contains(f.Name)))
                     .OrderBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Id, StringComparer.Ordinal).Distinct())
        {
            (string verdict, string message) = (f.Verdict, f.Message);
            if (verdict == "first-use")
            {
                bool inMod = f.Id != "member" && declared.Contains(f.Name);
                verdict = inMod ? "error" : verdict;
                message = inMod ? $"'{f.Name}' is a type of this mod; its namespace is not imported here"
                    : $"'{f.Name}'{f.Message} is not declared in the mod and no other file uses it: a typo, or the first use of a game member";
            }
            output.WriteLine($"{verdict}\t{f.Id}\t{f.Path}\t{f.Line}\t{SyntaxHelp.Cell(message)}");
        }
        return 0;
    }

    private sealed record Finding(string Verdict, string Id, string Path, int Line, string Message, string Name)
    {
        public static Finding Of(string verdict, Diagnostic d, string name) => new(
            verdict, d.Id, d.Location.SourceTree!.FilePath, d.Location.GetLineSpan().StartLinePosition.Line + 1,
            verdict == "first-use" ? "" : d.GetMessage(CultureInfo.InvariantCulture), name);
    }

    /// <summary>Members asked of an outside type. The compiler says nothing about them, so a misspelt one would go unnoticed.</summary>
    private static IEnumerable<Finding> OutsideMembers(SyntaxTree tree, SemanticModel model, Judge judge, Gone gone)
    {
        foreach (SimpleNameSyntax name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
        {
            ExpressionSyntax receiver = name.Parent switch
            {
                MemberAccessExpressionSyntax m when m.Name == name => m.Expression,
                MemberBindingExpressionSyntax b when b.Name == name => b.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
                _ => null,
            };
            if (receiver == null) continue;
            SymbolInfo info = model.GetSymbolInfo(name);
            if (info.Symbol != null || !info.CandidateSymbols.IsEmpty) continue;
            ITypeSymbol owner = model.GetTypeInfo(receiver).Type;
            if (owner != null && !judge.Murky(owner) || gone.Left(name, name.Identifier.Text, model)) continue; // the compiler reports this one itself
            string type = owner?.Name;
            if (string.IsNullOrEmpty(type) && receiver is IdentifierNameSyntax bare && char.IsUpper(bare.Identifier.Text[0])) type = bare.Identifier.Text;
            yield return new Finding("first-use", "member", tree.FilePath, SyntaxHelp.Line(name.Identifier), string.IsNullOrEmpty(type) ? "" : $" (on {type})", name.Identifier.Text);
        }
    }

    private static HashSet<string> DeclaredTypeNames(Workspace workspace)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (SyntaxTree tree in workspace.Trees)
            foreach (SyntaxNode node in tree.GetRoot().DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax))
                if (node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) names.Add(SyntaxHelp.NameToken(node).Text);
        return names;
    }

    private static HashSet<string> KnownOutsideNames(Workspace workspace, HashSet<string> changed, HashSet<string> asked)
    {
        var known = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        if (asked.Count == 0) return new();
        Parallel.ForEach(workspace.Trees.Where(t => !changed.Contains(t.FilePath)), tree =>
        {
            SemanticModel model = null;
            foreach (SyntaxToken token in tree.GetRoot().DescendantTokens())
            {
                if (!token.IsKind(SyntaxKind.IdentifierToken) || !asked.Contains(token.Text) || known.ContainsKey(token.Text) || token.Parent is not SimpleNameSyntax name) continue;
                model ??= workspace.Compilation.GetSemanticModel(tree, ignoreAccessibility: true);
                SymbolInfo info = model.GetSymbolInfo(name);
                if (info.Symbol is null && info.CandidateSymbols.IsEmpty || info.Symbol is { } s && !s.Locations.Any(l => l.IsInSource)) known[token.Text] = true;
            }
        });
        return known.Keys.ToHashSet(StringComparer.Ordinal);
    }
}

/// <summary>Decides whether an error stands on its own or only follows from a type outside the mod that is not available.</summary>
internal sealed class Judge(SemanticModel model)
{
    /// <summary>Ours: a real mistake. Otherwise OutsideName is the unresolved name, or null when the error only follows from one.</summary>
    public (bool Ours, string OutsideName) Decide(Diagnostic diagnostic)
    {
        SyntaxNode root = model.SyntaxTree.GetRoot();
        SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        switch (diagnostic.Id)
        {
            case "CS0246" or "CS0400" or "CS0234":
                return (false, LastName(node));
            case "CS0103":
                return UnknownName(node);
            case "CS1061" or "CS0117":
                return UnknownMember(node);
            case "CS0115":
                return Murky(EnclosingType(node)) ? (false, SyntaxHelp.NameToken(node.FirstAncestorOrSelf<MemberDeclarationSyntax>()).Text) : (true, null);
            case "CS0120":
                return (!StandsForOutsideType(node), null);
            case "CS1729":
                return (!TouchesOutside(node) && !Murky(EnclosingType(node)), null);
            case "CS0165" or "CS0170" or "CS0177" or "CS0269":
                return (!AssignedByOutsideCall(node), null);
            case "CS0161" or "CS0126" or "CS0127" or "CS1997":
                return (!Murky((model.GetEnclosingSymbol(node.SpanStart) as IMethodSymbol ?? model.GetDeclaredSymbol(node.FirstAncestorOrSelf<MemberDeclarationSyntax>()!) as IMethodSymbol)?.ReturnType), null);
            case "CS1503" or "CS1739":
                return (!TouchesOutside(node) || node.FirstAncestorOrSelf<ArgumentListSyntax>() is { Parent: { } call } list && Candidates(call) is { Length: > 0 } own && own.All(c => Mismatch(c, list) != null), null);
            // Arity and duplicate errors never depend on what an outside type looks like.
            case "CS7036" or "CS1501" or "CS0111" or "CS0101" or "CS0102" or "CS0128" or "CS0136":
                return (true, null);
            default:
                return (!TouchesOutside(node), null);
        }
    }

    private (bool, string) UnknownName(SyntaxNode node)
    {
        string name = LastName(node);
        if (char.IsUpper(name[0]) && InTypePosition(node) || node.Ancestors().OfType<BaseTypeDeclarationSyntax>().Any(t => Murky(model.GetDeclaredSymbol(t)))) return (false, name);
        return (true, null);
    }

    /// <summary>Places where a bare name can be a type although the grammar reads an expression: <c>Mathf.Abs</c>, <c>x is Unit</c>.</summary>
    private static bool InTypePosition(SyntaxNode node) => node.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Expression == node,
        ConstantPatternSyntax or CaseSwitchLabelSyntax or TypeArgumentListSyntax => true,
        BinaryExpressionSyntax binary => binary.Right == node && (binary.IsKind(SyntaxKind.IsExpression) || binary.IsKind(SyntaxKind.AsExpression)),
        ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } } => true,
        _ => false,
    };

    /// <summary>
    /// "Missile.Fire()" in a static method binds to the mod's own property <c>Missile</c> once the type of that name is
    /// missing; and with the base class missing even <c>GetType()</c> looks out of reach.
    /// </summary>
    private bool StandsForOutsideType(SyntaxNode node)
    {
        ISymbol symbol = model.GetSymbolInfo(node).Symbol ?? model.GetSymbolInfo(node).CandidateSymbols.FirstOrDefault();
        if (symbol is IPropertySymbol or IFieldSymbol) return InTypePosition(node);
        return symbol?.ContainingType?.SpecialType == SpecialType.System_Object && Murky(EnclosingType(node));
    }

    private INamedTypeSymbol EnclosingType(SyntaxNode node) =>
        node.FirstAncestorOrSelf<BaseTypeDeclarationSyntax>() is { } type ? model.GetDeclaredSymbol(type) : null;

    private (bool, string) UnknownMember(SyntaxNode node)
    {
        ExpressionSyntax receiver = node.FirstAncestorOrSelf<SyntaxNode>(n => n is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax) switch
        {
            MemberAccessExpressionSyntax m => m.Expression,
            MemberBindingExpressionSyntax b => b.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
            _ => null,
        };
        if (receiver == null) return (!TouchesOutside(node), null);
        ITypeSymbol type = model.GetTypeInfo(receiver).Type ?? model.GetSymbolInfo(receiver).Symbol as ITypeSymbol;
        return type == null || Murky(type) ? (false, LastName(node)) : (true, null);
    }

    /// <summary>
    /// Calls to the mod's own methods that cannot be right, where the compiler keeps quiet because another argument has an
    /// outside type: too many or too few arguments, an unknown argument name, or a known type that does not convert.
    /// </summary>
    public IEnumerable<(SyntaxNode Call, string Message)> SilentCalls(SyntaxNode root)
    {
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            ArgumentListSyntax list = node switch
            {
                InvocationExpressionSyntax i => i.ArgumentList,
                BaseObjectCreationExpressionSyntax c => c.ArgumentList,
                ConstructorInitializerSyntax c => c.ArgumentList,
                _ => null,
            };
            if (list == null || !list.Arguments.Any(a => Murky(model.GetTypeInfo(a.Expression).Type) || model.GetTypeInfo(a.Expression).Type == null)) continue;
            IMethodSymbol[] candidates = Candidates(node);
            string[] reasons = candidates.Select(c => Mismatch(c, list)).ToArray();
            if (reasons.Length > 0 && reasons.All(r => r != null)) yield return (node, $"{candidates[0].ContainingType.Name}.{candidates[0].Name}: {reasons[0]}");
        }
    }

    /// <summary>The methods an unbound call could mean, or none when it is bound or one of them is not the mod's own.</summary>
    private IMethodSymbol[] Candidates(SyntaxNode call)
    {
        SymbolInfo info = model.GetSymbolInfo(call);
        if (info.Symbol != null) return Array.Empty<IMethodSymbol>();
        SyntaxNode target = call is InvocationExpressionSyntax invocation ? invocation.Expression : call;
        IMethodSymbol[] found = (info.CandidateSymbols.IsEmpty ? model.GetMemberGroup(target) : info.CandidateSymbols).OfType<IMethodSymbol>().ToArray();
        return found.Any(c => c.DeclaringSyntaxReferences.IsEmpty || Murky(c.ContainingType) && c.IsExtensionMethod) ? Array.Empty<IMethodSymbol>() : found;
    }

    private string Mismatch(IMethodSymbol method, ArgumentListSyntax list)
    {
        // A generic method's parameter types are not settled until the call binds; only the count can be judged.
        bool generic = method.IsGenericMethod || method.ContainingType.IsGenericType;
        var given = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < list.Arguments.Count; i++)
        {
            ArgumentSyntax argument = list.Arguments[i];
            IParameterSymbol parameter;
            if (argument.NameColon is { } named)
            {
                parameter = method.Parameters.FirstOrDefault(p => p.Name == named.Name.Identifier.Text);
                if (parameter == null) return $"no parameter named '{named.Name.Identifier.Text}'";
            }
            else if (i < method.Parameters.Length) parameter = method.Parameters[i];
            else if (method.Parameters.LastOrDefault() is { IsParams: true } rest) parameter = rest;
            else return $"takes {method.Parameters.Length} arguments, {list.Arguments.Count} given";
            given.Add(parameter.Name);
            if (generic || parameter.IsParams || Murky(parameter.Type) || !argument.RefKindKeyword.IsKind(SyntaxKind.None)) continue;
            ITypeSymbol type = model.GetTypeInfo(argument.Expression).Type;
            if (type == null || Murky(type) || type is ITypeParameterSymbol) continue;
            if (!model.ClassifyConversion(argument.Expression, parameter.Type).IsImplicit) return $"argument {i + 1} is '{type.ToDisplayString()}', parameter '{parameter.Name}' is '{parameter.Type.ToDisplayString()}'";
        }
        IParameterSymbol missing = method.Parameters.FirstOrDefault(p => !p.IsOptional && !p.IsParams && !given.Contains(p.Name));
        return missing == null ? null : $"no argument for parameter '{missing.Name}'";
    }

    private static string LastName(SyntaxNode node) => node switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.Text,
        AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
        SimpleNameSyntax s => s.Identifier.Text,
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        _ => node.DescendantTokens().LastOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)).Text,
    };

    /// <summary>
    /// True when the variable gets its value from an <c>out</c> argument or a pattern in a statement that names something
    /// outside: such a statement does not bind, so nothing seems to assign the variable.
    /// </summary>
    private bool AssignedByOutsideCall(SyntaxNode node)
    {
        SyntaxNode scope = node.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if (scope == null) return false;
        // CS0170 names a field: "entry.Mode" is unassigned because "entry" is. CS0177 names no variable at all.
        SyntaxNode variable = node is MemberAccessExpressionSyntax access ? access.Expression : node;
        string name = variable is SimpleNameSyntax simple ? simple.Identifier.Text : null;
        foreach (SyntaxNode place in scope.DescendantNodes())
        {
            bool assigns = place switch
            {
                ArgumentSyntax a => (a.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) || a.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)) && (name == null || a.DescendantTokens().Any(t => t.Text == name)),
                SingleVariableDesignationSyntax d => d.Identifier.Text == name,
                _ => false,
            };
            if (assigns && TouchesOutside(place)) return true;
        }
        return false;
    }

    /// <summary>True when anything in the surrounding statement or declaration has a type that is not available.</summary>
    private bool TouchesOutside(SyntaxNode node)
    {
        SyntaxNode scope = node.FirstAncestorOrSelf<SyntaxNode>(n => n is StatementSyntax and not BlockSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or MemberDeclarationSyntax or AttributeSyntax or ConstructorInitializerSyntax) ?? node;
        IEnumerable<SyntaxNode> parts = scope is MemberDeclarationSyntax or BlockSyntax ? node.DescendantNodesAndSelf() : scope.DescendantNodesAndSelf(n => n is not BlockSyntax || n == scope);
        foreach (SyntaxNode part in parts)
        {
            if (part is not (ExpressionSyntax or PatternSyntax)) continue;
            TypeInfo type = model.GetTypeInfo(part);
            if (Murky(type.Type) || Murky(type.ConvertedType)) return true;
            SymbolInfo info = model.GetSymbolInfo(part);
            foreach (ISymbol symbol in info.Symbol != null ? new[] { info.Symbol } : info.CandidateSymbols.AsEnumerable())
            {
                if (symbol is ITypeSymbol named && Murky(named)) return true;
                if (symbol is IMethodSymbol method && (Murky(method.ReturnType) || method.Parameters.Any(p => Murky(p.Type)) || method.TypeParameters.Any(p => Murky(p)) || method.TypeArguments.Any(Murky))) return true;
                if (symbol is IPropertySymbol property && Murky(property.Type) || symbol is IFieldSymbol field && Murky(field.Type)) return true;
                if (symbol.ContainingType is { } owner && Murky(owner)) return true;
            }
            if (part is SimpleNameSyntax && info.Symbol == null && info.CandidateSymbols.IsEmpty && type.Type == null) return true;
        }
        return false;
    }

    /// <summary>True for a type that is missing, or whose shape depends on one that is: base, interface, element, argument.</summary>
    public bool Murky(ITypeSymbol type)
    {
        switch (type)
        {
            case null: return false;
            case IErrorTypeSymbol: return true;
            case IArrayTypeSymbol array: return Murky(array.ElementType);
            case IPointerTypeSymbol pointer: return Murky(pointer.PointedAtType);
            case ITypeParameterSymbol parameter: return parameter.ConstraintTypes.Any(Murky);
            case INamedTypeSymbol named:
                if (named.TypeArguments.Any(a => a is not ITypeParameterSymbol && Murky(a))) return true;
                if (named.TypeKind == TypeKind.Delegate && named.DelegateInvokeMethod is { } invoke && (Murky(invoke.ReturnType) || invoke.Parameters.Any(p => Murky(p.Type)))) return true;
                for (INamedTypeSymbol b = named.BaseType; b != null; b = b.BaseType) if (b.TypeKind == TypeKind.Error || b.TypeArguments.Any(a => a is IErrorTypeSymbol)) return true;
                return named.AllInterfaces.Any(i => i.TypeKind == TypeKind.Error);
            default: return false;
        }
    }
}
