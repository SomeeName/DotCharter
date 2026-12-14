using DotCharter.Core.Domain.Events;

namespace DotCharter.Core.Timing;

public interface ITimedElement
{
    double GetTimeMs(IList<BeatMarker> beats);
}
