using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The server's side of <see cref="ChartOperationRegistry" />: for each step a client may send, the step type it
///     becomes and the fields it takes, by their JSON names. <c>propose_steps</c> refuses any other field from this
///     table, and <c>list_operations</c> shows it beside the registry's own description and refusals, so neither can
///     drift from the other.
/// </summary>
internal static class McpStepCatalog
{
    // Each step's contract by the op a client writes, from the [JsonDerivedType] list on ChartStepArg.
    private static readonly Dictionary<string, Type> Contracts = typeof(ChartStepArg)
        .GetCustomAttributes<JsonDerivedTypeAttribute>()
        .ToDictionary(a => (string)a.TypeDiscriminator!, a => a.DerivedType);

    private static readonly Dictionary<OperationStepOp, McpStepEntry> Entries = typeof(OperationStepOp)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (Op: (OperationStepOp)f.GetValue(null)!, Step: f.GetCustomAttribute<McpStepAttribute>()))
        .Where(f => f.Step is not null)
        .ToDictionary(f => f.Op, f => new McpStepEntry(f.Step!.StepType, Contracts[Spell(f.Op)], FieldsOf(Contracts[Spell(f.Op)])));

    private static readonly Dictionary<Type, OperationStepOp> OpsByContract = Entries.ToDictionary(e => e.Value.Contract, e => e.Key);

    /// <summary>Every field any step takes, by its JSON name.</summary>
    public static readonly HashSet<string> WireFields = [.. FieldsOf(typeof(StepSchema)).Where(f => f != "op")];

    /// <summary>Every step the server reads, in the order of <see cref="OperationStepOp" />.</summary>
    public static IReadOnlyList<OperationStepOp> Ops => [.. Entries.Keys.Order()];

    /// <summary>The step type <paramref name="op" /> becomes and the fields it takes.</summary>
    public static McpStepEntry Of(OperationStepOp op) =>
        Entries.TryGetValue(op, out var entry) ? entry : throw new McpToolException($"unknown step {op}");

    /// <summary>The op whose contract is <paramref name="contract" />.</summary>
    public static OperationStepOp OpOf(Type contract) => OpsByContract[contract];

    /// <summary>The op's name as a client writes it (<c>powerChord</c>).</summary>
    public static string Spell(OperationStepOp op) => JsonNamingPolicy.CamelCase.ConvertName(op.ToString());

    /// <summary>
    ///     The <c>list_operations</c> answer: every step on <paramref name="registry" /> with its client name, the fields
    ///     it takes, what it does and the refusals it gives, plus the refusals every step may meet.
    /// </summary>
    public static object List(ChartOperationRegistry registry) => new
    {
        commonRefusals = ChartOperationRegistry.CommonRefusals,
        operations = registry.Describe().Select(info =>
        {
            var op = Entries.Where(e => e.Value.StepType == info.StepType).Select(e => (OperationStepOp?)e.Key).FirstOrDefault();
            return new
            {
                op = op is { } known ? Spell(known) : null,
                step = info.Op,
                description = info.Description,
                fields = op is { } listed ? Entries[listed].Fields : [],
                refusals = info.Refusals
            };
        }).ToList()
    };

    /// <summary>
    ///     The <c>describe_op</c> answer for the step a client spells <paramref name="name" />: the registry's sentence, the
    ///     step's own detail and its family's notes, its fields, its refusals and an example payload.
    /// </summary>
    public static object Describe(ChartOperationRegistry registry, string name)
    {
        var op = Ops.Cast<OperationStepOp?>().FirstOrDefault(o => Spell(o!.Value) == name) ??
                 throw new McpToolException($"there is no step \"{name}\"; the steps are {string.Join(", ", Ops.Select(Spell))}; {McpJson.ReloadHint}");
        var info = registry.Describe().FirstOrDefault(i => i.StepType == Entries[op].StepType) ??
                   throw new McpToolException($"the step \"{name}\" is not on the app's list");
        return new
        {
            op = name,
            step = info.Op,
            description = info.Description,
            detail = McpStepGuide.Detail(op),
            notes = McpStepGuide.NotesOf(op),
            fields = Entries[op].Fields,
            refusals = info.Refusals,
            commonRefusals = ChartOperationRegistry.CommonRefusals,
            example = McpStepExamples.Example(op)
        };
    }

    // A contract's JSON fields in the order its record declares them.
    private static IReadOnlyList<string> FieldsOf(Type contract) =>
    [
        .. contract.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First().GetParameters()
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name!))
    ];

    /// <summary>Every step name as a client writes it, comma-separated, for the <c>propose_steps</c> description.</summary>
    public static string Names() => string.Join(", ", Ops.Select(Spell));
}

/// <summary>
///     One <see cref="OperationStepOp" />'s line in the step catalogue: the registry's step type it becomes. The JSON
///     fields it takes are its contract's (<see cref="ChartStepArg" />), in the order the contract declares them.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class McpStepAttribute(Type stepType) : Attribute
{
    /// <summary>The <see cref="ChartOperationRegistry" /> step type the op becomes.</summary>
    public Type StepType { get; } = stepType;
}

/// <summary>A step the server reads: the registry's step type, the contract it decodes into and the JSON fields it takes.</summary>
internal sealed record McpStepEntry(Type StepType, Type Contract, IReadOnlyList<string> Fields);
