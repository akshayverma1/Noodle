using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

Console.InputEncoding = Encoding.UTF8;
var inputs = JsonSerializer.Deserialize<Dictionary<string, Project>>(Console.In.ReadToEnd())!;
var source = inputs.Values.SelectMany(input => input.Files).Distinct().ToDictionary(file => file, File.ReadAllText);
var game = References(inputs["Release"].Managed);
var tests = inputs["Tests"];
var pack = Directory.GetDirectories(Path.Combine(tests.Packs, "Microsoft.NETCore.App.Ref"))
    .OrderByDescending(dir => Version.TryParse(Path.GetFileName(dir), out var version) ? version : null)
    .Select(dir => Path.Combine(dir, "ref", tests.Framework)).FirstOrDefault(Directory.Exists)
    ?? throw new DirectoryNotFoundException($"No reference pack installed for {tests.Framework}.");

// Documentation IDs match overloads across separate compilations, including linked files.
var members = new Dictionary<string, (ISymbol Symbol, HashSet<string> Uses)>();
var calls = new Dictionary<string, HashSet<string>>();
var reached = new HashSet<string>();
var literals = new HashSet<string>();
var expressions = new List<(string Pattern, ExpressionSyntax Code)>();
const int minimumTokens = 15;
Scan("Release", game, "Core", "Release");
Scan("Smoke", game, "Core", "Smoke");
Scan("SaveCheck", game, "SaveCheck");
Scan("Adapter", game, "Core", "Adapter");
Scan("Tests", References(pack), "Portable", "Tests");

var candidates = members.Values.Where(item => !item.Uses.Contains("Release")).ToArray();
var unused = candidates.Count(item => item.Uses.Count == 0);
Console.WriteLine($"Scanned {members.Count} Release members. Found {unused} without direct references " +
    $"and {candidates.Length - unused} referenced only outside Release.");
Console.WriteLine("Direct C# references include writes. Reflection, serialization and generated calls need manual review.");
foreach (var (symbol, uses) in candidates.OrderBy(item => item.Uses.Count > 0)
             .ThenBy(item => At(item.Symbol), StringComparer.Ordinal))
{
    var label = uses.Count == 0 ? "No direct references" : string.Join(", ", uses.Order());
    var hint = literals.Contains(symbol.Name) ? " [name in string]" : "";
    Console.WriteLine($"  {label,-21} {At(symbol)}  {symbol.ToDisplayString()}{hint}");
}

// Follow references from callbacks and initializers. A method with callers
// can still belong exclusively to a test-only solver or an isolated cycle.
var pending = new Queue<string>(reached);
while (pending.TryDequeue(out var caller))
    if (calls.TryGetValue(caller, out var children))
        foreach (var child in children)
            if (reached.Add(child)) pending.Enqueue(child);
Console.WriteLine("Referenced in Release but no path found from callbacks or initializers:");
foreach (var item in members.Where(m => m.Value.Uses.Contains("Release") && !reached.Contains(m.Key)).Select(m => m.Value))
    Console.WriteLine($"  {At(item.Symbol)}  {item.Symbol.ContainingType.Name}.{item.Symbol.Name}");

Console.WriteLine($"Repeated conditions and calls across Release files ({minimumTokens}+ tokens, ignoring local names and formatting):");
foreach (var group in expressions.GroupBy(item => item.Pattern, item => item.Code))
{
    if (group.Select(expr => expr.SyntaxTree).Distinct().Count() < 2) continue;
    Console.WriteLine($"  {group.First()}");
    Console.WriteLine("    " + string.Join(", ", group.Select(expr => Position(expr.GetLocation()))));
}

// Keep constants, operators, member names and argument order significant.
// Number local names in order of appearance so f(a,a) differs from f(a,b).
static string Pattern(ExpressionSyntax expr, SemanticModel model)
{
    var locals = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
    return string.Join(" ", expr.DescendantTokens().Select(token =>
    {
        if (token.Parent is not IdentifierNameSyntax name) return token.Text;
        var symbol = model.GetSymbolInfo(name).Symbol;
        if (symbol is not (ILocalSymbol or IParameterSymbol)) return token.Text;
        if (!locals.TryGetValue(symbol, out int index)) locals[symbol] = index = locals.Count;
        return "$" + index;
    }));
}

static string At(ISymbol symbol) => Position(symbol.Locations.First(loc => loc.IsInSource));

static string Position(Location location)
{
    var span = location.GetLineSpan();
    return $"{Path.GetRelativePath(Environment.CurrentDirectory, span.Path)}:{span.StartLinePosition.Line + 1}";
}

static MetadataReference[] References(string directory) =>
    Directory.GetFiles(directory, "*.dll").Select(path => MetadataReference.CreateFromFile(path)).ToArray();

void Scan(string name, MetadataReference[] references, params string[] projects)
{
    // Compile the relevant Core source alongside each consumer for reference analysis.
    // SaveCheck deliberately runs without Noodle. This is not a replacement for a build.
    var trees = projects.SelectMany(key => inputs[key].Files.Select(file =>
        CSharpSyntaxTree.ParseText(source[file],
            new CSharpParseOptions(preprocessorSymbols: inputs[key].Symbols), file)));
    var compilation = CSharpCompilation.Create(name, trees, references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0)
        throw new InvalidOperationException($"{errors.Length} {name} binding errors.\n" +
            string.Join("\n", errors.Take(8).Select(d => d.ToString())));
    Console.WriteLine($"{name}: {compilation.SyntaxTrees.Length} source files");
    // Includes dependencies needed to bind signatures. Unity generators and
    // the postprocessor may have additional requirements.
    var used = compilation.GetUsedAssemblyReferences()
        .Select(reference => Path.GetFileNameWithoutExtension(reference.Display));
    foreach (var assembly in inputs[name].References.Except(used, StringComparer.OrdinalIgnoreCase))
        Console.WriteLine($"  Check assembly reference: {assembly}");
    if (name == "Release")
        foreach (var type in compilation.Assembly.GlobalNamespace.GetNamespaceMembers())
            Collect(type);
    foreach (var tree in compilation.SyntaxTrees)
    {
        var model = compilation.GetSemanticModel(tree);
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is LiteralExpressionSyntax value && value.IsKind(SyntaxKind.StringLiteralExpression))
                literals.Add(value.Token.ValueText);
            if (name == "Release" && node is ExpressionSyntax expr &&
                (expr is InvocationExpressionSyntax || expr.Parent is IfStatementSyntax) &&
                expr.DescendantTokens().Skip(minimumTokens - 1).Any()) expressions.Add((Pattern(expr, model), expr));
            if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax
                or ElementAccessExpressionSyntax or ElementBindingExpressionSyntax))
                continue;
            var symbol = model.GetSymbolInfo(node).Symbol;
            if (symbol is IMethodSymbol { ReducedFrom: { } method }) symbol = method;
            if (symbol?.OriginalDefinition.GetDocumentationCommentId() is not { } id || !members.TryGetValue(id, out var member))
                continue;
            member.Uses.Add(name);
            if (name != "Release") continue;

            var owner = model.GetEnclosingSymbol(node.SpanStart);
            while (owner is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
                owner = owner.ContainingSymbol;
            if (owner is IMethodSymbol { AssociatedSymbol: { } property }) owner = property;
            // Treat all code outside tracked members as an entry point, including
            // IMod, ECS overrides and Burst jobs. A delegate reference also counts.
            if (owner is IFieldSymbol || owner?.GetDocumentationCommentId() is not { } parent || !members.ContainsKey(parent))
                reached.Add(id);
            else
            {
                if (!calls.TryGetValue(parent, out var targets)) calls[parent] = targets = new();
                targets.Add(id);
            }
        }
    }
}

void Collect(INamespaceOrTypeSymbol container)
{
    foreach (var symbol in container.GetMembers())
    {
        if (symbol is INamespaceOrTypeSymbol nested) { Collect(nested); continue; }
        if (symbol.IsImplicitlyDeclared || symbol.IsOverride || symbol.IsAbstract || symbol.IsVirtual ||
            symbol is IMethodSymbol { IsPartialDefinition: true } ||
            symbol.ContainingType.TypeKind is TypeKind.Enum or TypeKind.Interface ||
            symbol is not (IPropertySymbol or IFieldSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.Constructor }))
            continue;
        // Unity jobs, IMod and localization callbacks are invoked through their interfaces.
        var owner = symbol.ContainingType;
        if (owner.AllInterfaces.SelectMany(i => i.GetMembers(symbol.Name))
            .Any(m => SymbolEqualityComparer.Default.Equals(owner.FindImplementationForInterfaceMember(m), symbol)))
            continue;
        if (symbol is IFieldSymbol && owner.GetAttributes().Any(a => a.AttributeClass?.Name == "SerializableAttribute"))
            continue;
        if (symbol.GetDocumentationCommentId() is { } id) members[id] = (symbol, new());
    }
}

record Project(string[] Files, string[] References, string[] Symbols, string Managed, string Packs, string Framework);
