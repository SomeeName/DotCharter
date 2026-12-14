namespace DotCharter.Tests.Infrastructure;

/// <summary>
///     The partial-file ratchet (#1754). A new partial file is the easy way past a size limit, so the number of files
///     per partial type may only go DOWN (<see cref="PartialTypePins" />), and a type may become partial only where a
///     generator needs it (<see cref="PartialTypeIndex.GeneratorReasons" />). Every size lint measures a split type as
///     one unit (<see cref="PartialTypeIndex" />); when a limit fails, extract a collaborator with its own
///     responsibility and tests.
/// </summary>
public sealed class PartialTypeRatchetTests
{
    [Fact]
    public void NoPartialTypeGainsAFileAndEveryPinIsTight()
    {
        var measured = PartialTypeIndex.ProductTypes.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var failures = Violations(PartialTypeIndex.ProductTypes, PartialTypePins.FileCounts);

        Assert.True(measured.Count > 300, $"only {measured.Count} partial types found; the scan is broken");
        Assert.True(failures.Count == 0,
            "The partial files of a type may only go down. Extract a collaborator with its own responsibility and " +
            "tests instead of a new partial file:\n  " + string.Join("\n  ", failures));
    }

    [Fact]
    public void Probe_an_extra_partial_file_fails_and_a_removed_one_asks_to_lower_the_pin()
    {
        var types = PartialTypeIndex.Build([("P/Big.cs", "namespace P; partial class Big { }"), ("P/Big.More.cs", "namespace P; partial class Big { }")]);
        var pins = new Dictionary<string, int>(StringComparer.Ordinal) { ["P/P.Big"] = 1 };
        Assert.Contains(Violations(types, pins), v => v.Contains("2 files, pin 1", StringComparison.Ordinal));

        pins["P/P.Big"] = 3;
        Assert.Contains(Violations(types, pins), v => v.Contains("lower the pin", StringComparison.Ordinal));

        pins["P/P.Big"] = 2;
        Assert.Empty(Violations(types, pins));
    }

    [Fact]
    public void Probe_a_new_partial_type_needs_a_generator_reason()
    {
        var plain = PartialTypeIndex.Build([("P/Plain.cs", "namespace P; partial class Plain { void M() { } }")]);
        Assert.Contains(Violations(plain, new Dictionary<string, int>()), v => v.Contains("[GeneratedRegex]", StringComparison.Ordinal));

        string[] allowed =
        [
            "namespace P; partial class A { [System.Text.RegularExpressions.GeneratedRegex(\"x\")] private static partial Regex R(); }",
            "namespace P; partial class A { [LibraryImport(\"x\")] private static partial void F(); }",
            "namespace P; partial class A { [ObservableProperty] private int _x; }",
            "namespace P; partial class A { [RelayCommand] private void Go() { } }",
            "namespace P; [JsonSerializable(typeof(int))] partial class A : JsonSerializerContext { }",
            "namespace P; partial class A { partial class Inner { [GeneratedRegexAttribute(\"x\")] private static partial Regex R(); } }",
        ];
        Assert.All(allowed, source => Assert.Empty(Violations(PartialTypeIndex.Build([("P/A.cs", source)]), new Dictionary<string, int>())));
        Assert.Empty(Violations(PartialTypeIndex.Build([("P/View.axaml.cs", "namespace P; partial class View { }")]), new Dictionary<string, int>()));
    }

    [Fact]
    public void Probe_a_type_moved_into_a_new_partial_file_is_measured_as_one_unit()
    {
        var types = PartialTypeIndex.Build(
        [
            ("P/Big.cs", "namespace P; partial class Big { void A() { } }"),
            ("P/Moved.cs", "namespace P { partial class Big { void B() { } } }"),
            ("P/Other.cs", "namespace P; class Other { }"),
        ]);
        var units = PartialTypeIndex.Units(types);

        Assert.Equal(["P/Big.cs", "P/Moved.cs"], units["P/Moved.cs"]);
        Assert.Equal("P/Big.cs", PartialTypeIndex.UnitName(units["P/Moved.cs"]));
        Assert.False(units.ContainsKey("P/Other.cs"));
    }

    internal static List<string> Violations(IEnumerable<PartialType> types, IReadOnlyDictionary<string, int> pins)
    {
        var failures = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            seen.Add(type.Key);
            var files = type.Files.Length;
            if (pins.TryGetValue(type.Key, out var pin))
            {
                if (files > pin) failures.Add($"{type.Key}: {files} files, pin {pin}; no new partial files");
                else if (files < pin) failures.Add($"{type.Key}: {files} files against a pin of {pin}, lower the pin");
                else if (files == 1 && type.GeneratorNeedsIt) failures.Add($"{type.Key}: one file and a generator needs it partial, delete its pin");
            }
            else if (files > 1)
            {
                failures.Add($"{type.Key}: a new partial file ({files} files: {string.Join(", ", type.Files)}); extract a collaborator instead");
            }
            else if (!type.GeneratorNeedsIt)
            {
                failures.Add($"{type.Key}: a new partial type ({type.Files[0]}). A type may be partial only for a generator: " +
                    PartialTypeIndex.GeneratorReasons);
            }
        }

        failures.AddRange(pins.Keys.Where(k => !seen.Contains(k)).Select(k => $"{k}: no longer a partial type, delete its pin"));
        return failures;
    }
}
