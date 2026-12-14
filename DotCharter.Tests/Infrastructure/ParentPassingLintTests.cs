namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     No helper reaches back into its parent (#1795). When a type is too big, its jobs move into collaborators that
///     get the data and services they need; a class that takes the view model, service or <c>App</c> it was carved
///     from (<see cref="ParentPassingIndex" />) only moved code into another file. The helpers that did so when the
///     lint landed are pinned in <see cref="ParentPassingPins" />, each with its reason; the list may only shrink.
/// </summary>
public sealed class ParentPassingLintTests
{
    [Fact]
    public void NoNewHelperTakesItsParentAndEveryPinIsStillNeeded()
    {
        var found = ParentPassingIndex.Product;
        var failures = Violations(found, ParentPassingPins.Pinned);

        Assert.True(found.Count > 0 || ParentPassingPins.Pinned.Count == 0, "the scan found nothing; it is broken");
        Assert.True(failures.Count == 0,
            "A helper that takes its parent is not a collaborator. Give the new class the data and services it needs " +
            "(or a small interface of its own), not the view model, service or App it came from:\n  " +
            string.Join("\n  ", failures));
    }

    [Fact]
    public void EveryPinHasAReason()
    {
        Assert.All(ParentPassingPins.Pinned, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        Assert.All(ParentPassingPins.Pinned.Keys, k => Assert.Contains(" <- ", k, StringComparison.Ordinal));
    }

    [Fact]
    public void Probe_a_helper_taking_its_parent_view_model_fails()
    {
        var found = ParentPassingIndex.Find(
        [
            ("P/Vm/BigViewModel.cs",
                "namespace P; public sealed class BigViewModel { public int A; public int B; public int C; private readonly BigLaunch _launch; " +
                "public BigViewModel() { _launch = new(this); } }"),
            ("P/Vm/BigLaunch.cs", "namespace P; internal sealed class BigLaunch(BigViewModel owner) { int Sum() => owner.A; }"),
            ("P/Other/BigMath.cs",
                "namespace P; internal static class BigMath { public static int Sum(BigViewModel vm) => vm.A + vm.B + vm.C; }"),
            ("P/Other/BigCard.cs",
                "namespace P; internal sealed class BigCard { private readonly BigViewModel _vm; " +
                "public BigCard(BigViewModel vm) { _vm = vm; } int Sum() => _vm.A + this._vm.B + _vm.C; }"),
        ]);

        Assert.Equal(["P/Other/BigCard.cs::BigCard <- BigViewModel", "P/Other/BigMath.cs::BigMath <- BigViewModel", "P/Vm/BigLaunch.cs::BigLaunch <- BigViewModel"],
            found.Select(f => f.Key));
        Assert.Contains(Violations(found, new Dictionary<string, string>()), v => v.Contains("BigLaunch <- BigViewModel", StringComparison.Ordinal));
    }

    [Fact]
    public void Probe_a_collaborator_that_gets_its_data_or_an_interface_passes()
    {
        var found = ParentPassingIndex.Find(
        [
            ("P/Vm/BigViewModel.cs", "namespace P; public sealed class BigViewModel { public int A; public int B; public int C; }"),
            ("P/Vm/IBigHost.cs", "namespace P; public interface IBigService { int A { get; } }"),
            ("P/Vm/BigLaunch.cs", "namespace P; internal sealed class BigLaunch(IBigService host, int count) { int Sum() => host.A + count; }"),
            ("P/Vm/BigUser.cs", "namespace P; internal sealed class BigUser(BigViewModel shared) { int Sum() => shared.A + shared.B; }"),
            ("P/Vm/Nested.cs", "namespace P; public sealed partial class BigViewModel { sealed class Inner(BigViewModel o) { } }"),
            ("P/Other/BigReader.cs", "namespace P; internal static class BigReader { public static int A(BigViewModel vm) => vm.A; }"),
        ]);

        Assert.Empty(found);
    }

    [Fact]
    public void Probe_a_pin_that_no_longer_matches_must_be_deleted()
    {
        var pins = new Dictionary<string, string> { ["P/Gone.cs::Gone <- BigViewModel"] = "reason" };
        Assert.Contains(Violations([], pins), v => v.Contains("delete its pin", StringComparison.Ordinal));
    }

    internal static List<string> Violations(IEnumerable<ParentPass> found, IReadOnlyDictionary<string, string> pins)
    {
        var failures = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pass in found)
        {
            seen.Add(pass.Key);
            if (!pins.ContainsKey(pass.Key)) failures.Add(pass.Describe());
        }

        failures.AddRange(pins.Keys.Where(k => !seen.Contains(k)).Order(StringComparer.Ordinal)
            .Select(k => $"{k}: no longer takes its parent, delete its pin"));
        return failures;
    }
}
