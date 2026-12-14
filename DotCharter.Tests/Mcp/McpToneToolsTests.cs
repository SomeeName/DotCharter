using System.Text.Json;
using System.Text.Json.Nodes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The tone tools (#1144) over a real MCP client: what they read, every kind held, applied as one undo step and
///     undone value for value, every refusal with its code, and the stale cases. The project has the tones "clean" (the
///     base) and "crunch" (slot A and a tone change), and "spare", which nothing uses.
/// </summary>
public sealed class McpToneToolsTests
{
    private static readonly string[] CleanDescriptor = [RsToneAuthoring.CleanDescriptorUIName];

    [Fact]
    public async Task Get_tones_and_get_tone_read_the_projects_tones_and_their_uses()
    {
        await using var rig = await StartAsync();
        rig.Fixture.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(16), ToneName = "ghost" });

        var tones = await rig.ReadAsync("get_tones");
        var crunch = await rig.ReadAsync("get_tone", new { key = "crunch" });
        var (missing, isError) = await rig.CallAsync("get_tone", new { key = "nope" });

        Assert.Equal(["clean", "crunch", "spare"], tones.GetProperty("tones").EnumerateArray().Select(t => t.GetProperty("key").GetString()));
        Assert.Equal([1, 2, 0], tones.GetProperty("tones").EnumerateArray().Select(t => t.GetProperty("uses").GetInt32()));
        Assert.Equal("ghost", Assert.Single(tones.GetProperty("undefinedKeys").EnumerateArray()).GetString());
        Assert.Equal(ToneRevisions.Of(Tone(rig, "crunch")), crunch.GetProperty("revision").GetInt64());
        Assert.Equal(["PrePedal2", "Amp", "Cabinet"], crunch.GetProperty("gear").EnumerateArray().Select(g => g.GetProperty("slot").GetString()));
        var knob = ToneProposalFixture.Amp.Knobs![0];
        Assert.Equal(knob.DefaultValue, crunch.GetProperty("gear")[1].GetProperty("knobs").GetProperty(knob.Key).GetSingle());
        Assert.Equal(["slotA", "toneChange"], crunch.GetProperty("uses").EnumerateArray().Select(u => u.GetProperty("place").GetString()));
        Assert.Equal("3.1", crunch.GetProperty("uses")[1].GetProperty("at").GetString());
        Assert.True(isError);
        Assert.Contains("get_tones", missing, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_gear_catalog_pages_through_exactly_the_shipped_catalogue()
    {
        await using var rig = await StartAsync();
        var keys = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await rig.ReadAsync("get_gear_catalog", cursor is null ? null : new { cursor });
            Assert.Equal(cursor is null, page.TryGetProperty("rules", out var rules));
            if (cursor is null) Assert.Equal(32, rules.GetProperty("descriptors").GetArrayLength());
            keys.AddRange(page.GetProperty("gear").EnumerateArray().Select(g => g.GetProperty("key").GetString()!));
            cursor = page.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
            pages++;
        } while (cursor is not null && pages < 100);

        var shipped = new[] { RsGearType.Amp, RsGearType.Cabinet, RsGearType.Pedal, RsGearType.Rack }
            .SelectMany(t => RsToneAuthoring.GearOptions(RsGearCatalog.Shared, t)).Select(g => g.Key);
        Assert.True(pages > 1);
        Assert.Equal(shipped, keys);

        var one = await rig.ReadAsync("get_gear_catalog", new { type = "amp", keys = new[] { ToneProposalFixture.Amp.Key } });
        var knob = Assert.Single(one.GetProperty("gear").EnumerateArray()).GetProperty("knobs")[0];
        Assert.Equal(ToneProposalFixture.Amp.Knobs![0].MaxValue, knob.GetProperty("max").GetSingle());
        var rack = await rig.ReadAsync("get_gear_catalog", new { search = ToneProposalFixture.Rack.Key });
        Assert.Contains(rack.GetProperty("gear").EnumerateArray(), g => g.GetProperty("key").GetString() == ToneProposalFixture.Rack.Key);
    }

    [Fact]
    public async Task Get_tone_slots_reads_the_base_the_slots_and_the_tone_changes()
    {
        await using var rig = await StartAsync();

        var slots = await rig.ReadAsync("get_tone_slots", new { arrangement = 0, arrangementName = "Lead" });

        Assert.Equal("clean", slots.GetProperty("default").GetString());
        Assert.Equal(["crunch"], slots.GetProperty("tones").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(["crunch"], slots.GetProperty("exported").GetProperty("slots").EnumerateArray().Select(t => t.GetString()));
        var change = Assert.Single(slots.GetProperty("toneChanges").EnumerateArray());
        Assert.Equal("3.1", change.GetProperty("position").GetProperty("at").GetString());
        Assert.Equal("crunch", change.GetProperty("tone").GetString());
    }

    [Fact]
    public async Task A_new_tone_is_held_applied_as_one_step_and_undone()
    {
        await using var rig = await StartAsync();
        var knob = ToneProposalFixture.Amp.Knobs![0];

        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone", New(amp: new
        {
            slot = "Amp",
            gear = ToneProposalFixture.Amp.Key,
            knobs = new[] { new { knob = knob.Key, value = knob.MaxValue } }
        }), () =>
        {
            Assert.True(RsToneJsonParser.TryParse(Tone(rig, "lead").Json, out var tone));
            Assert.Equal(("lead", "Lead tone", -10f), (tone!.Key, tone.Name, tone.VolumeDb));
            Assert.Equal(knob.MaxValue, tone.Amp.KnobValues[knob.Key]);
            Assert.Equal(ToneProposalFixture.Amp.Knobs.Count, tone.Amp.KnobValues.Count);
        });
    }

    [Fact]
    public async Task An_edit_of_one_knob_leaves_everything_else_value_for_value()
    {
        await using var rig = await StartAsync();
        var crunch = Tone(rig, "crunch");
        var before = JsonNode.Parse(crunch.Json)!;
        var knob = ToneProposalFixture.OtherAmpKnob(crunch);

        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone_edit", new
        {
            key = "crunch",
            revision = ToneRevisions.Of(crunch),
            gear = new[] { new { slot = "Amp", knobs = new[] { new { knob = knob.Knob, value = knob.Value } } } }
        }, () =>
        {
            var after = JsonNode.Parse(Tone(rig, "crunch").Json)!;
            Assert.Equal(knob.Value, after["GearList"]!["Amp"]!["KnobValues"]![knob.Knob]!.GetValue<float>());
            Assert.Equal("Skin_Über", after["GearList"]!["PrePedal2"]!["Skin"]!.GetValue<string>());
            Assert.Equal("2.0", after["GearList"]!["PrePedal2"]!["SkinIndex"]!.ToJsonString());
            Assert.Equal("-7.100", after["MacVolume"]!.GetValue<string>());
            before["GearList"]!["Amp"]!["KnobValues"]![knob.Knob] = knob.Value;
            Assert.True(JsonNode.DeepEquals(before, after), "something the edit did not name changed");
        });
    }

    [Fact]
    public async Task An_edit_changes_name_volume_descriptors_and_gear_in_one_step()
    {
        await using var rig = await StartAsync();

        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone_edit", new
        {
            key = "crunch",
            revision = ToneRevisions.Of(Tone(rig, "crunch")),
            name = "Big crunch",
            volumeDb = -8.5,
            descriptors = new[] { "$[27156]CRUNCH", "$[35724]LEAD" },
            gear = new object[]
            {
                new { slot = "Amp", gear = ToneProposalFixture.OtherAmp.Key },
                new { slot = "PrePedal2", remove = true },
                new { slot = "Rack1", gear = ToneProposalFixture.Rack.Key }
            }
        }, () =>
        {
            Assert.True(RsToneJsonParser.TryParse(Tone(rig, "crunch").Json, out var tone));
            Assert.Equal(("Big crunch", -8.5f, ToneProposalFixture.OtherAmp.Key), (tone!.Name, tone.VolumeDb, tone.Amp.GearKey));
            Assert.Equal("Big crunch", Tone(rig, "crunch").Name);
            Assert.Equal(["$[27156]CRUNCH", "$[35724]LEAD"], tone.ToneDescriptors);
            Assert.Empty(tone.PrePedals);
            Assert.Equal(ToneProposalFixture.Rack.Key, Assert.Single(tone.Racks).GearKey);
        }, changes: 6);
    }

    [Fact]
    public async Task A_rename_takes_every_use_with_it_in_the_same_step()
    {
        await using var rig = await StartAsync();

        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone_rename",
            new { key = "crunch", revision = ToneRevisions.Of(Tone(rig, "crunch")), newKey = "drive" }, () =>
            {
                var lead = rig.Fixture.Arrangement;
                Assert.Equal("drive", lead.ToneA);
                Assert.Equal("drive", Assert.Single(lead.ToneNames));
                Assert.Equal("drive", Assert.Single(lead.ToneChanges).ToneName);
                Assert.Equal("drive", JsonNode.Parse(Tone(rig, "drive").Json)!["Key"]!.GetValue<string>());
            }, changes: 3);
    }

    [Fact]
    public async Task An_unused_tone_is_deleted_and_a_used_one_is_refused_with_its_places()
    {
        await using var rig = await StartAsync();

        var refused = await rig.ReadAsync("propose_tone_delete", new { key = "crunch", revision = ToneRevisions.Of(Tone(rig, "crunch")) });

        Assert.Equal(ChartProposalRejectionCodes.ToneInUse, Code(refused));
        var reason = refused.GetProperty("rejections")[0].GetProperty("reason").GetString()!;
        Assert.Contains("slot A of \"Lead\"", reason, StringComparison.Ordinal);
        Assert.Contains("1 tone change(s) in \"Lead\"", reason, StringComparison.Ordinal);
        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone_delete", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")) },
            () => Assert.DoesNotContain(rig.Fixture.Project.ToneDefinitions, t => t.Key == "spare"));
    }

    [Fact]
    public async Task Get_tones_marks_each_tone_unused_or_lists_the_arrangements_and_places_that_use_it()
    {
        await using var rig = await StartAsync();

        var tones = (await rig.ReadAsync("get_tones")).GetProperty("tones").EnumerateArray().ToDictionary(t => t.GetProperty("key").GetString()!);

        Assert.False(tones["clean"].GetProperty("unused").GetBoolean());
        var clean = Assert.Single(tones["clean"].GetProperty("usedIn").EnumerateArray());
        Assert.Equal("Lead", clean.GetProperty("arrangementName").GetString());
        Assert.Equal(["base"], clean.GetProperty("places").EnumerateArray().Select(p => p.GetString()));
        var crunch = Assert.Single(tones["crunch"].GetProperty("usedIn").EnumerateArray());
        Assert.Equal(1, crunch.GetProperty("toneChangeCount").GetInt32());
        Assert.Equal(["3.1"], crunch.GetProperty("toneChanges").EnumerateArray().Select(p => p.GetString()));
        Assert.True(tones["spare"].GetProperty("unused").GetBoolean());
        Assert.Equal(0, tones["spare"].GetProperty("usedIn").GetArrayLength());
    }

    [Fact]
    public async Task Remove_unused_deletes_every_unused_tone_in_one_undo_step_and_keeps_the_used_ones()
    {
        await using var rig = await StartAsync();
        ToneProposalFixture.AddTone(rig.Fixture.Project, "spare2");

        await HeldThenAppliedThenUndoneAsync(rig, "propose_tone_delete", new { removeUnused = true }, () =>
            Assert.Equal(["clean", "crunch"], rig.Fixture.Project.ToneDefinitions.Select(t => t.Key)), changes: 2);
    }

    [Fact]
    public async Task Remove_unused_never_removes_a_tone_only_a_tone_change_in_another_arrangement_uses_and_refuses_when_all_are_used()
    {
        await using var rig = await StartAsync();
        rig.Fixture.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(16), ToneName = "spare" });

        var refused = await rig.ReadAsync("propose_tone_delete", new { removeUnused = true });

        Assert.Equal(ChartProposalRejectionCodes.NoChange, Code(refused));
        Assert.Equal(3, rig.Fixture.Project.ToneDefinitions.Count);
    }

    [Fact]
    public async Task Arrangement_tones_tick_the_list_and_leave_the_slots_to_export()
    {
        await using var rig = await StartAsync();

        await HeldThenAppliedThenUndoneAsync(rig, "propose_arrangement_tones",
            new { arrangement = 0, arrangementName = "Lead", revision = rig.Fixture.Arrangement.GetRevision(), tones = new[] { "crunch", "spare" } }, () =>
            {
                var lead = rig.Fixture.Arrangement;
                Assert.Equal(("clean", "clean", "crunch", ""), (lead.ToneBase, lead.StartingTone, lead.ToneA, lead.ToneB));
                Assert.Equal(["crunch", "spare"], lead.ToneNames);
            });
    }

    [Fact]
    public async Task A_bad_new_tone_is_refused_with_the_code_that_fits()
    {
        await using var rig = await StartAsync();
        var (amp, pedal) = (ToneProposalFixture.Amp, ToneProposalFixture.Pedal);
        object Knob(string key, object value) => new { slot = "Amp", gear = amp.Key, knobs = new[] { new { knob = key, value } } };

        await RefusedAsync(rig, "tone-exists", "propose_tone", New(key: "CRUNCH"));
        await RefusedAsync(rig, "bad-tone-key", "propose_tone", New(key: "my tone"));
        await RefusedAsync(rig, "name-invalid", "propose_tone", New(name: " padded"));
        await RefusedAsync(rig, "unknown-gear", "propose_tone", New(amp: new { slot = "Amp", gear = "Amp_Invented" }));
        await RefusedAsync(rig, "wrong-gear-type", "propose_tone", New(amp: new { slot = "Amp", gear = pedal.Key }));
        await RefusedAsync(rig, "wrong-gear-type", "propose_tone", New(more: new { slot = "Rack1", gear = pedal.Key }));
        await RefusedAsync(rig, "unknown-slot", "propose_tone", New(more: new { slot = "PrePedal5", gear = pedal.Key }));
        await RefusedAsync(rig, "duplicate", "propose_tone", New(more: new { slot = "Amp", gear = amp.Key }));
        await RefusedAsync(rig, "unknown-knob", "propose_tone", New(amp: Knob("Amp_Invented_Gain", 1)));
        await RefusedAsync(rig, "unknown-knob", "propose_tone", New(amp: Knob(pedal.Knobs![0].Key, pedal.Knobs[0].DefaultValue)));
        await RefusedAsync(rig, "knob-out-of-range", "propose_tone", New(amp: Knob(amp.Knobs![0].Key, amp.Knobs[0].MaxValue + 1)));
        await RefusedAsync(rig, "volume-out-of-range", "propose_tone", New(volumeDb: 3));
        await RefusedAsync(rig, "unknown-descriptor", "propose_tone", New(descriptors: ["Clean"]));
        await RefusedAsync(rig, "malformed", "propose_tone", New(descriptors: []));
        await RefusedAsync(rig, "slot-required", "propose_tone", new
        {
            key = "lead",
            name = "Lead",
            volumeDb = -10,
            descriptors = CleanDescriptor,
            gear = new[] { new { slot = "Amp", gear = amp.Key } }
        });
    }

    [Fact]
    public async Task A_bad_edit_rename_delete_or_slot_change_is_refused_with_the_code_that_fits()
    {
        await using var rig = await StartAsync();
        var crunch = ToneRevisions.Of(Tone(rig, "crunch"));
        var revision = rig.Fixture.Arrangement.GetRevision();
        object Edit(object gear) => new { key = "crunch", revision = crunch, gear = new[] { gear } };
        object Tones(params string[] keys) => new { arrangement = 0, arrangementName = "Lead", revision, tones = keys };

        await RefusedAsync(rig, "unknown-tone", "propose_tone_edit", new { key = "nope", revision = 1, volumeDb = -9 });
        await RefusedAsync(rig, "stale-revision", "propose_tone_edit", new { key = "crunch", revision = crunch + 1, volumeDb = -9 });
        await RefusedAsync(rig, "malformed", "propose_tone_edit", new { key = "crunch", revision = crunch });
        await RefusedAsync(rig, "no-change", "propose_tone_edit", new { key = "crunch", revision = crunch, volumeDb = -12 });
        await RefusedAsync(rig, "slot-empty", "propose_tone_edit", Edit(new { slot = "Rack1", remove = true }));
        await RefusedAsync(rig, "slot-required", "propose_tone_edit", Edit(new { slot = "Cabinet", remove = true }));
        await RefusedAsync(rig, "malformed", "propose_tone_edit", Edit(new { slot = "Amp" }));
        await RefusedAsync(rig, "unknown-knob", "propose_tone_edit",
            Edit(new { slot = "Amp", knobs = new[] { new { knob = ToneProposalFixture.Pedal.Knobs![0].Key, value = 1 } } }));
        await RefusedAsync(rig, "tone-exists", "propose_tone_rename", new { key = "crunch", revision = crunch, newKey = "spare" });
        await RefusedAsync(rig, "bad-tone-key", "propose_tone_rename", new { key = "crunch", revision = crunch, newKey = " drive" });
        await RefusedAsync(rig, "stale-revision", "propose_tone_delete", new { key = "spare", revision = 1 });
        await RefusedAsync(rig, "unknown-tone", "propose_arrangement_tones", Tones("crunch", "nope"));
        await RefusedAsync(rig, "duplicate", "propose_arrangement_tones", Tones("crunch", "crunch"));
        await RefusedAsync(rig, "no-change", "propose_arrangement_tones", Tones("crunch"));
        await RefusedAsync(rig, "stale-revision", "propose_arrangement_tones",
            new { arrangement = 0, arrangementName = "Lead", revision = revision + 1, tones = new[] { "crunch", "spare" } });

        Tone(rig, "spare").Json = "{}";
        await RefusedAsync(rig, "tone-unreadable", "propose_tone_edit", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")), volumeDb = -9 });
        rig.Fixture.Arrangement.ArrangementType = ArrangementType.Vocal;
        await RefusedAsync(rig, "unknown-arrangement", "propose_arrangement_tones", Tones("crunch", "spare"));
    }

    [Fact]
    public async Task Unticking_a_tone_a_tone_change_uses_is_refused()
    {
        await using var rig = await StartAsync();

        await RefusedAsync(rig, "tone-in-use", "propose_arrangement_tones", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision = rig.Fixture.Arrangement.GetRevision(),
            tones = new[] { "spare" }
        });
    }

    [Fact]
    public async Task Apply_turns_stale_and_writes_nothing_when_the_tone_the_slots_or_the_project_changed()
    {
        await using var rig = await StartAsync();
        var f = rig.Fixture;
        var revision = f.Arrangement.GetRevision();
        var edit = await IdAsync(rig, "propose_tone_edit", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")), volumeDb = -9 });
        var delete = await IdAsync(rig, "propose_tone_delete", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")) });
        var create = await IdAsync(rig, "propose_tone", New());
        var other = await IdAsync(rig, "propose_tone", New(key: "lead2"));
        var slots = await IdAsync(rig, "propose_arrangement_tones", new { arrangement = 0, arrangementName = "Lead", revision, tones = new[] { "crunch", "spare" } });

        f.Arrangement.ToneC = "spare";
        Tone(rig, "spare").Json = Tone(rig, "spare").Json.Replace("-12.000", "-11.000", StringComparison.Ordinal);
        ToneProposalFixture.AddTone(f.Project, "Lead");
        var before = Snapshot(f.Project);

        foreach (var id in new[] { edit, delete, create, slots })
        {
            Assert.Equal(ChartProposalApplyResult.Stale, f.Host.Apply(id, f.Project, f.History));
            Assert.Equal(ChartProposalHost.StaleToneChanged, f.Host.List().Single(p => p.Id == id).StaleReason);
        }

        Assert.Equal(ChartProposalApplyResult.Stale, f.Host.Apply(other, new ChartProposalFixture().Project, f.History));
        Assert.Equal(ChartProposalHost.StaleOtherProject, f.Host.List().Single(p => p.Id == other).StaleReason);
        Assert.Equal(before, Snapshot(f.Project));
        Assert.Empty(f.History.GetUndoSteps());
    }

    [Fact]
    public async Task A_tone_that_came_into_use_since_is_not_deleted_at_apply()
    {
        await using var rig = await StartAsync();
        var f = rig.Fixture;
        var delete = await IdAsync(rig, "propose_tone_delete", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")) });
        f.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(20), ToneName = "spare" });

        Assert.Equal(ChartProposalApplyResult.Stale, f.Host.Apply(delete, f.Project, f.History));

        Assert.Contains(f.Project.ToneDefinitions, t => t.Key == "spare");
    }

    [Fact]
    public async Task Tone_proposals_count_against_the_same_limit_and_are_listed_by_tone()
    {
        await using var rig = await StartAsync();
        for (var i = 0; i < ChartProposalHost.MaxHeldPerSource; i++) await IdAsync(rig, "propose_tone", New(key: "t" + i));

        await RefusedAsync(rig, "too-many", "propose_tone", New(key: "late"));

        var first = (await rig.ReadAsync("list_proposals")).GetProperty("proposals")[0];
        Assert.Equal("tone", first.GetProperty("kind").GetString());
        Assert.Equal("t0", first.GetProperty("tone").GetString());
        Assert.False(first.TryGetProperty("arrangement", out _));
        Assert.True((await rig.ReadAsync("withdraw_proposal", new { id = first.GetProperty("id").GetString() })).GetProperty("withdrawn").GetBoolean());
    }

    /// <summary>#1151: the row said "Out of date" while the list only said held; the stored status stays held, so an undo brings it back.</summary>
    [Fact]
    public async Task A_held_proposal_the_chart_moved_away_from_is_listed_with_the_rows_reason_until_an_undo()
    {
        await using var rig = await StartAsync();
        var f = rig.Fixture;
        var id = await IdAsync(rig, "propose_tone_delete", new { key = "spare", revision = ToneRevisions.Of(Tone(rig, "spare")) });
        Assert.False((await ListedAsync()).TryGetProperty("outOfDate", out _));

        var use = new ToneChange { Position = ChartProposalFixture.At(20), ToneName = "spare" };
        f.Arrangement.ToneChanges.Add(use);
        var listed = await ListedAsync();
        Assert.Equal("held", listed.GetProperty("status").GetString());
        Assert.Equal(ChartProposalHost.StaleToneChanged, listed.GetProperty("outOfDate").GetString());
        Assert.Equal(f.Host.OutOfDateReason(id, f.Project), listed.GetProperty("outOfDate").GetString());

        f.Arrangement.ToneChanges.Remove(use);
        Assert.False((await ListedAsync()).TryGetProperty("outOfDate", out _));

        async Task<System.Text.Json.JsonElement> ListedAsync() =>
            Assert.Single((await rig.ReadAsync("list_proposals")).GetProperty("proposals").EnumerateArray());
    }

    private static async Task<McpTestRig> StartAsync()
    {
        var f = new ChartProposalFixture();
        foreach (var key in new[] { "clean", "crunch", "spare" }) ToneProposalFixture.AddTone(f.Project, key);
        f.Arrangement.ToneBase = f.Arrangement.StartingTone = "clean";
        f.Arrangement.ToneA = "crunch";
        f.Arrangement.ToneNames.Add("crunch");
        f.Arrangement.ToneChanges.Add(new ToneChange { Position = ChartProposalFixture.At(8), ToneName = "crunch" });
        return await McpTestRig.StartAsync(f);
    }

    private static async Task HeldThenAppliedThenUndoneAsync(McpTestRig rig, string tool, object args, Action applied, int changes = 1)
    {
        var f = rig.Fixture;
        var before = Snapshot(f.Project);
        var verdict = await rig.ReadAsync(tool, args);
        Assert.True(verdict.GetProperty("status").GetString() == "held", verdict.ToString());
        Assert.Equal(changes, verdict.GetProperty("changes").GetInt32());
        Assert.Equal(before, Snapshot(f.Project));

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.GetProperty("id").GetString()!, f.Project, f.History));
        applied();
        var after = Snapshot(f.Project);
        Assert.Single(f.History.GetUndoSteps());
        f.History.Undo();
        Assert.Equal(before, Snapshot(f.Project));
        f.History.Redo();
        Assert.Equal(after, Snapshot(f.Project));
    }

    private static async Task<string> IdAsync(McpTestRig rig, string tool, object args)
    {
        var verdict = await rig.ReadAsync(tool, args);
        Assert.True(verdict.GetProperty("status").GetString() == "held", verdict.ToString());
        return verdict.GetProperty("id").GetString()!;
    }

    private static async Task RefusedAsync(McpTestRig rig, string code, string tool, object args)
    {
        var before = Snapshot(rig.Fixture.Project);
        var verdict = await rig.ReadAsync(tool, args);
        Assert.Equal((tool, code), (tool, Code(verdict)));
        Assert.False(string.IsNullOrWhiteSpace(verdict.GetProperty("rejections")[0].GetProperty("reason").GetString()));
        Assert.Equal(before, Snapshot(rig.Fixture.Project));
    }

    private static string? Code(JsonElement verdict) =>
        verdict.GetProperty("status").GetString() == "rejected" ? verdict.GetProperty("rejections")[0].GetProperty("code").GetString() : "held";

    private static object New(string key = "lead", string name = "Lead tone", double volumeDb = -10, string[]? descriptors = null,
        object? amp = null, object? more = null)
    {
        var gear = new List<object>
        {
            amp ?? new { slot = "Amp", gear = ToneProposalFixture.Amp.Key },
            new { slot = "Cabinet", gear = RsToneJsonParser.DefaultCabinetKey }
        };
        if (more is not null) gear.Add(more);
        return new { key, name, volumeDb, descriptors = descriptors ?? CleanDescriptor, gear };
    }

    private static ToneDefinition Tone(McpTestRig rig, string key) => rig.Fixture.Project.ToneDefinitions.Single(t => t.Key == key);

    private static string Snapshot(ChartProject project) => string.Join("\n",
    [
        .. project.ToneDefinitions.Select(t => $"{t.Key}|{t.Name}|{t.Json}"),
        .. project.Arrangements.Select(a => string.Join("|", a.ToneBase, a.StartingTone, a.ToneA, a.ToneB, a.ToneC, a.ToneD,
            string.Join(",", a.ToneNames), string.Join(",", a.ToneChanges.Select(c => $"{c.Position.BeatId}:{c.ToneName}"))))
    ]);
}
