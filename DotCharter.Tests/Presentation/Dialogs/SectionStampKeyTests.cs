using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     The repeat-last Stamp section key. It used to skip silently until a section had been saved this session
///     (the owner's log: "Stamp section skipped: no marker has been saved yet."); now the status line says why.
/// </summary>
public sealed class SectionStampKeyTests
{
    [Fact]
    public void With_nothing_placed_yet_it_says_so_and_writes_nothing()
    {
        var rig = new InlineEditRig();

        Assert.False(SectionStampKey.Stamp(rig.Events, new FractionalPosition(8), rig.Chart.State, rig.Chart.Services.Localization));

        Assert.Empty(rig.Lead.EventPoints);
        Assert.Equal(rig.Chart.Services.Localization["Status_StampSection_NothingYet"], rig.Chart.State.MainDisplayMessage);
    }

    [Fact]
    public void It_repeats_the_last_section_and_says_when_it_is_already_there()
    {
        var rig = new InlineEditRig();
        rig.Events.RememberLastMarker("chorus", "chorus");

        Assert.True(SectionStampKey.Stamp(rig.Events, new FractionalPosition(8), rig.Chart.State, rig.Chart.Services.Localization));
        Assert.Equal("chorus", Assert.Single(rig.Lead.EventPoints).Section);

        Assert.False(SectionStampKey.Stamp(rig.Events, new FractionalPosition(8), rig.Chart.State, rig.Chart.Services.Localization));
        Assert.Single(rig.Lead.EventPoints);
        Assert.Equal(rig.Chart.Services.Localization.Format("Status_StampSection_AlreadyThere", RsSectionCatalog.DisplayName("chorus")),
            rig.Chart.State.MainDisplayMessage);
    }
}
