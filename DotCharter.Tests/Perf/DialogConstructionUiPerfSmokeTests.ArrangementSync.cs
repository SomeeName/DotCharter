// Copy edits to another arrangement: the rows that pick which kinds of edit and which measures to copy (#1383).

using Avalonia.Controls;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Tests.Perf;

public sealed partial class DialogConstructionUiPerfSmokeTests
{
    /// <summary>
    ///     The four kind-of-edit boxes and the two measure fields are built, attached and laid out with a real size, in
    ///     the long-text variant too, where the German and Japanese labels are longest.
    /// </summary>
    [Theory]
    [InlineData(DotCharter.Presentation.Fakes.FakeVariantNames.Default)]
    [InlineData(DotCharter.Presentation.Fakes.FakeVariantNames.LongText)]
    public async Task ArrangementSync_LaysOutTheKindsOfEditAndTheMeasureRange(string variant)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var entry = HostedDialogs.Single(e => e.Contract == typeof(IArrangementSyncScreen));
            WithHostedDialog(entry, variant, (dialog, _) =>
            {
                foreach (var name in new[] { "FeaturesRow", "MeasuresRow" })
                {
                    var row = Descendants<Grid>(dialog).FirstOrDefault(g => g.Name == name);
                    Assert.True(row is not null, $"the {name} row is gone");
                    Assert.True(row!.Bounds.Width > 1 && row.Bounds.Height > 1, $"{name} laid out {row.Bounds}");
                }

                var features = Descendants<Grid>(dialog).Single(g => g.Name == "FeaturesRow");
                var boxes = Descendants<CheckBox>(features).ToList();
                Assert.Equal(4, boxes.Count);
                Assert.All(boxes, b =>
                {
                    Assert.True(b.Bounds.Width > 1 && b.Bounds.Height > 1, $"a kind-of-edit box laid out {b.Bounds}");
                    Assert.True(b.IsChecked, "every kind of edit is picked by default");
                });

                var measures = Descendants<Grid>(dialog).Single(g => g.Name == "MeasuresRow");
                var fields = Descendants<NumericUpDown>(measures).ToList();
                Assert.Equal(2, fields.Count);
                Assert.All(fields, f => Assert.True(f.Bounds.Width > 1 && f.Bounds.Height > 1, $"a measure field laid out {f.Bounds}"));
            });
        }, TestContext.Current.CancellationToken);
    }
}
