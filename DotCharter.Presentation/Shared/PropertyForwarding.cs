using System.ComponentModel;

namespace DotCharter.Presentation.Shared;

/// <summary>A screen's properties that only read a part change whenever the part does: <see cref="Forward" /> raises them.</summary>
internal static class PropertyForwarding
{
    public static void Forward(INotifyPropertyChanged source, Action<string> raise, params string[] names) =>
        source.PropertyChanged += (_, _) => Array.ForEach(names, raise);
}
