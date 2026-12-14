namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1391: get_charting_rules returns the charter's charting rules from the app settings: each checked rule with
///     whether it is on and the finding code it raises, and the notes as plain text. It needs no open chart. The
///     rules start off, so get_charting_rules and ping both list the ones that are off.
/// </summary>
public sealed class McpChartingRulesTests
{
    [Fact]
    public async Task TheRules_ComeFromTheAppSettings_WithTheirFindingCodes_AndTheNotes()
    {
        var config = new AppConfig();
        config.ChartingRules.PhraseHasSection = true;
        config.ChartingRules.NoOneFretFhpShift = true;
        config.ChartingRules.NoteOutsideKey = true;
        config.ChartingRules.NearRepeatBar = true;
        config.ChartingRules.FhpOneNoteMicroshift = true;
        config.ChartingRules.LimitToneEffects = true;
        config.ChartingRules.MaxToneEffects = 3;
        config.ChartingRules.Notes = "Phrases about every four measures.";
        await using var rig = await McpTestRig.StartAsync(config: () => config);
        rig.Chart.Project = null;

        var json = await rig.ReadAsync("get_charting_rules");

        var rules = json.GetProperty("rules").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!);
        Assert.Equal(["phraseHasSection", "emptySectionIsNoguitar", "fhpShiftOnNote", "noOneFretFhpShift", "noteOutsideKey", "nearRepeatBar", "fhpOneNoteMicroshift", "maxToneEffects"], rules.Keys);
        Assert.True(rules["phraseHasSection"].GetProperty("on").GetBoolean());
        Assert.False(rules["emptySectionIsNoguitar"].GetProperty("on").GetBoolean());
        Assert.False(rules["fhpShiftOnNote"].GetProperty("on").GetBoolean());
        Assert.True(rules["noOneFretFhpShift"].GetProperty("on").GetBoolean());
        Assert.True(rules["maxToneEffects"].GetProperty("on").GetBoolean());
        Assert.Equal(3, rules["maxToneEffects"].GetProperty("limit").GetInt32());
        Assert.Equal(["D118", "D119", "D120", "D121", "D133", "D134", "D129", "D122"], rules.Values.Select(r => r.GetProperty("finding").GetString()));
        Assert.Equal("Every phrase starts a section", rules["phraseHasSection"].GetProperty("rule").GetString());
        Assert.All(rules.Values, r => Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("detail").GetString())));
        Assert.Equal("Phrases about every four measures.", json.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task ASettingsChange_IsReadAtTheNextCall()
    {
        var config = new AppConfig();
        await using var rig = await McpTestRig.StartAsync(config: () => config);

        var before = await rig.ReadAsync("get_charting_rules");
        config.ChartingRules = new() { FhpShiftOnNote = true, Notes = "x" };
        var after = await rig.ReadAsync("get_charting_rules");

        Assert.All(before.GetProperty("rules").EnumerateArray(), r => Assert.False(r.GetProperty("on").GetBoolean()));
        Assert.Equal("", before.GetProperty("notes").GetString());
        Assert.True(after.GetProperty("rules")[2].GetProperty("on").GetBoolean());
        Assert.Equal("x", after.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task Ping_and_the_rules_list_the_rules_that_are_off()
    {
        var config = new AppConfig();
        config.ChartingRules.FhpShiftOnNote = true;
        await using var rig = await McpTestRig.StartAsync(config: () => config);

        var ping = await rig.ReadAsync("ping");
        var rules = await rig.ReadAsync("get_charting_rules");
        config.ChartingRules = new()
        {
            PhraseHasSection = true, EmptySectionIsNoguitar = true, FhpShiftOnNote = true, NoOneFretFhpShift = true, NoteOutsideKey = true, NearRepeatBar = true, FhpOneNoteMicroshift = true, LimitToneEffects = true
        };
        var allOn = await rig.ReadAsync("get_charting_rules");
        var pingAllOn = await rig.ReadAsync("ping");

        string[] off = ["phraseHasSection", "emptySectionIsNoguitar", "noOneFretFhpShift", "noteOutsideKey", "nearRepeatBar", "fhpOneNoteMicroshift", "maxToneEffects"];
        Assert.Equal(off, Ids(ping.GetProperty("chartingRulesOff")));
        Assert.Equal(off, Ids(rules.GetProperty("off")));
        Assert.Contains("raises no finding", rules.GetProperty("offNote").GetString(), StringComparison.Ordinal);
        Assert.Empty(Ids(allOn.GetProperty("off")));
        Assert.False(allOn.TryGetProperty("offNote", out _));
        Assert.Empty(Ids(pingAllOn.GetProperty("chartingRulesOff")));
    }

    private static string[] Ids(System.Text.Json.JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];
}
