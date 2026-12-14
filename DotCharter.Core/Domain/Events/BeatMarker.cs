namespace DotCharter.Core.Domain.Events;

public class BeatMarker
{
    public int BeatsInMeasure { get; set; } = 4;
    public double Bpm { get; set; } = 120.0;
    public bool IsAnchor { get; set; }

    /// <summary>The beat is held longer than its tempo says (a fermata): the beat strip shows the sign. Its length is in
    ///     the beat times, like any other beat's.</summary>
    public bool HasFermata { get; set; }
    public bool IsMeasure { get; set; }
    public int NoteDenominator { get; set; } = 4;
    public double Time { get; set; }

    public BeatMarker Clone()
    {
        var clone = new BeatMarker();
        clone.CopyFrom(this);
        return clone;
    }

    public void CopyFrom(BeatMarker other)
    {
        BeatsInMeasure = other.BeatsInMeasure;
        Bpm = other.Bpm;
        IsAnchor = other.IsAnchor;
        HasFermata = other.HasFermata;
        IsMeasure = other.IsMeasure;
        NoteDenominator = other.NoteDenominator;
        Time = other.Time;
    }
}
