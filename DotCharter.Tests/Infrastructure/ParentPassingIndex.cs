using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     One class that takes its parent (#1795): a constructor parameter, or a static method's first parameter, typed as
///     a concrete product view model, service or <c>App</c> that hands the class <c>this</c> or that the class reads
///     several members of.
/// </summary>
internal sealed record ParentPass(string File, string Helper, string Parent, string Entrance, int MembersRead, bool Beside, bool HandedThis)
{
    public string Key => $"{File}::{Helper} <- {Parent}";

    public string Describe() =>
        $"{Key} (through its {Entrance}; {(HandedThis ? "the parent hands it `this`, " : "")}{(Beside ? "beside it, " : "")}reads {MembersRead} of its members)";
}

/// <summary>
///     Finds helpers that reach back into the type they were carved from (#1795). A collaborator gets the data and
///     services it needs, not its parent: a class that takes <c>FooViewModel</c> (or <c>FooService</c>, or <c>App</c>)
///     and is handed <c>this</c> by it (<c>new Helper(this)</c>, <c>Helper.Run(this)</c>), or reads
///     <see cref="MinMembersRead" /> or more of its members, is still part of <c>FooViewModel</c>, only in another file. Syntax-only: a parent is any concrete product class whose name ends
///     in <c>ViewModel</c> or <c>Service</c>, or is <c>App</c>; interfaces never count.
/// </summary>
internal static class ParentPassingIndex
{
    public const int MinMembersRead = 3;

    private static readonly Lazy<IReadOnlyList<ParentPass>> ProductList =
        new(static () => Find(PartialTypeIndex.ProductCsFiles().Select(p => (p, RepoSnapshot.Text(p) ?? ""))));

    /// <summary>Every parent-passing helper in the product projects and the JuceSharp C# sources.</summary>
    public static IReadOnlyList<ParentPass> Product => ProductList.Value;

    /// <summary>The parent-passing helpers in these sources. Pure, so the probes can feed it planted files.</summary>
    public static IReadOnlyList<ParentPass> Find(IEnumerable<(string Path, string Source)> files)
    {
        var parsed = files
            .Select(f => (f.Path, Root: CSharpSyntaxTree.ParseText(f.Source, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot()))
            .ToArray();

        var parentFolders = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (path, root) in parsed)
        {
            foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => t is ClassDeclarationSyntax or RecordDeclarationSyntax))
            {
                var name = type.Identifier.Text;
                if (!IsParentName(name)) continue;
                if (!parentFolders.TryGetValue(name, out var folders)) parentFolders[name] = folders = new HashSet<string>(StringComparer.Ordinal);
                folders.Add(Folder(path));
            }
        }

        var handedThis = parsed.SelectMany(f => HandsItself(f.Root)).ToHashSet();

        var found = new Dictionary<string, ParentPass>(StringComparer.Ordinal);
        foreach (var (path, root) in parsed)
        {
            foreach (var helper in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                foreach (var (parameter, scope, entrance) in Entrances(helper))
                {
                    var parent = TypeName(parameter.Type);
                    if (parent is null || !parentFolders.TryGetValue(parent, out var folders) || IsOwnedBy(helper, parent)) continue;

                    var beside = folders.Contains(Folder(path));
                    var read = MembersRead(scope, Aliases(helper, parameter));
                    var handed = handedThis.Contains((helper.Identifier.Text, parent));
                    if (!handed && read < MinMembersRead) continue;

                    var pass = new ParentPass(path, helper.Identifier.Text, parent, entrance, read, beside, handed);
                    if (!found.TryGetValue(pass.Key, out var seen) || seen.MembersRead < read) found[pass.Key] = pass;
                }
            }
        }

        return [.. found.Values.OrderBy(p => p.Key, StringComparer.Ordinal)];
    }

    /// <summary>
    ///     Every (helper, parent) pair where code inside the parent hands <c>this</c> to the helper: <c>new Helper(this)</c>,
    ///     <c>Helper.Run(this)</c>, or <c>new(this)</c> stored in a field or property typed <c>Helper</c>.
    /// </summary>
    private static IEnumerable<(string Helper, string Parent)> HandsItself(SyntaxNode root)
    {
        foreach (var argument in root.DescendantNodes().OfType<ArgumentSyntax>().Where(a => a.Expression is ThisExpressionSyntax))
        {
            var owner = argument.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
            if (owner is null || argument.Parent?.Parent is not { } call) continue;

            var helper = call switch
            {
                ObjectCreationExpressionSyntax created => TypeName(created.Type),
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax type } } => type.Identifier.Text,
                ImplicitObjectCreationExpressionSyntax implicitNew => DeclaredType(owner, implicitNew),
                _ => null,
            };
            if (helper is not null) yield return (helper, owner.Identifier.Text);
        }
    }

    private static string? DeclaredType(TypeDeclarationSyntax owner, ImplicitObjectCreationExpressionSyntax created) => created.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } => TypeName(declaration.Type),
        EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => TypeName(property.Type),
        AssignmentExpressionSyntax assignment when StoredName(assignment.Left) is { } name => MemberType(owner, name),
        _ => null,
    };

    private static string? MemberType(TypeDeclarationSyntax owner, string name)
    {
        foreach (var member in owner.Members)
        {
            switch (member)
            {
                case FieldDeclarationSyntax field when field.Declaration.Variables.Any(v => v.Identifier.Text == name):
                    return TypeName(field.Declaration.Type);
                case PropertyDeclarationSyntax property when property.Identifier.Text == name:
                    return TypeName(property.Type);
            }
        }

        return null;
    }

    private static bool IsParentName(string name) =>
        name == "App" || name.EndsWith("ViewModel", StringComparison.Ordinal) || name.EndsWith("Service", StringComparison.Ordinal);

    /// <summary>The constructor parameters (with the whole class as scope) and each static method's first parameter (with the method).</summary>
    private static IEnumerable<(ParameterSyntax Parameter, SyntaxNode Scope, string Entrance)> Entrances(TypeDeclarationSyntax helper)
    {
        if (helper.ParameterList is { } primary)
        {
            foreach (var p in primary.Parameters) yield return (p, helper, "constructor");
        }

        foreach (var member in helper.Members)
        {
            switch (member)
            {
                case ConstructorDeclarationSyntax ctor when !ctor.Modifiers.Any(SyntaxKind.StaticKeyword):
                    foreach (var p in ctor.ParameterList.Parameters) yield return (p, helper, "constructor");
                    break;
                case MethodDeclarationSyntax method when method.Modifiers.Any(SyntaxKind.StaticKeyword) && method.ParameterList.Parameters.Count > 0:
                    yield return (method.ParameterList.Parameters[0], method, $"static {method.Identifier.Text}");
                    break;
            }
        }
    }

    /// <summary>The helper is the parent itself, nested in it, or derived from it: none of those is a carved-out helper.</summary>
    private static bool IsOwnedBy(TypeDeclarationSyntax helper, string parent) =>
        helper.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Any(t => t.Identifier.Text == parent)
        || helper.BaseList?.Types.Any(b => TypeName(b.Type) == parent) == true;

    private static string? TypeName(TypeSyntax? type) => type switch
    {
        NullableTypeSyntax n => TypeName(n.ElementType),
        QualifiedNameSyntax q => q.Right.Identifier.Text,
        AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
        IdentifierNameSyntax i => i.Identifier.Text,
        _ => null,
    };

    /// <summary>The parameter's name plus every field or property of the helper it is stored in.</summary>
    private static HashSet<string> Aliases(TypeDeclarationSyntax helper, ParameterSyntax parameter)
    {
        var name = parameter.Identifier.Text;
        var aliases = new HashSet<string>(StringComparer.Ordinal) { name };
        foreach (var assignment in helper.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if (Unwrap(assignment.Right) is IdentifierNameSyntax { Identifier.Text: var right } && right == name && StoredName(assignment.Left) is { } left)
                aliases.Add(left);
        }

        foreach (var declarator in helper.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (declarator.Initializer?.Value is { } value && Unwrap(value) is IdentifierNameSyntax { Identifier.Text: var init } && init == name)
                aliases.Add(declarator.Identifier.Text);
        }

        foreach (var property in helper.Members.OfType<PropertyDeclarationSyntax>())
        {
            if (property.Initializer?.Value is { } value && Unwrap(value) is IdentifierNameSyntax { Identifier.Text: var init } && init == name)
                aliases.Add(property.Identifier.Text);
        }

        return aliases;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce => Unwrap(coalesce.Left),
        ParenthesizedExpressionSyntax p => Unwrap(p.Expression),
        _ => expression,
    };

    private static string? StoredName(ExpressionSyntax left) => left switch
    {
        IdentifierNameSyntax i => i.Identifier.Text,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var n } => n.Identifier.Text,
        _ => null,
    };

    private static int MembersRead(SyntaxNode scope, HashSet<string> aliases) =>
        scope.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(m => m.Expression switch
            {
                IdentifierNameSyntax i => aliases.Contains(i.Identifier.Text),
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var n } => aliases.Contains(n.Identifier.Text),
                _ => false,
            })
            .Select(m => m.Name.Identifier.Text)
            .Distinct(StringComparer.Ordinal)
            .Count();

    private static string Folder(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];
}
