using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Screens.Dialogs;

public sealed partial class GpImportViewModel
{
    /// <summary>One track of the score; chosen by default, merging into its same-named arrangement when there is one.</summary>
    internal sealed class TrackRow : ObservableObject, IGpTrackRow
    {
        private readonly Action _changed;
        private bool _isSelected = true;
        private int _targetIndex;

        public TrackRow(int id, string name, IReadOnlyList<string> targets, Action changed)
        {
            Id = id;
            Name = name;
            Targets = targets;
            _changed = changed;
            var sameName = targets.ToList().FindIndex(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
            _targetIndex = sameName >= 0 ? sameName : targets.Count > 0 ? 0 : -1;
        }

        public int Id { get; }

        public string Name { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (SetProperty(ref _isSelected, value)) _changed();
            }
        }

        public IReadOnlyList<string> Targets { get; }

        public int TargetIndex
        {
            get => _targetIndex;
            set => SetProperty(ref _targetIndex, value);
        }
    }
}
