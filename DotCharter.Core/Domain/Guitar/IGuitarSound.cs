using System.Collections.ObjectModel;
using DotCharter.Core.Domain.Primitives;

namespace DotCharter.Core.Domain.Guitar;

public interface IGuitarSound
{
    bool Accent { get; set; }

    /// <summary>A staccato mark: played short. Rocksmith has no such mark; <see cref="RocksmithMarks" /> exports it as an accent.</summary>
    bool Staccato { get; set; }

    /// <summary>
    ///     A slide-in mark: the note is reached by a short slide from a few frets below or above, with no written start
    ///     fret. Rocksmith has no such mark; <see cref="RocksmithSlideIns" /> exports it as a short note that slides in.
    /// </summary>
    SlideInDirection SlideIn { get; set; }

    /// <summary>
    ///     The fret a slide-in starts on when the charter sets it; null leaves it to <see cref="RocksmithSlideIns" />,
    ///     which starts it from the hand position before the note. Means nothing without a <see cref="SlideIn" /> mark.
    /// </summary>
    int? SlideInFret { get; set; }

    /// <summary>A left-hand tap: the fretting hand sounds the note on its own, with no pick. Rocksmith has no such mark;
    /// <see cref="RocksmithMarks" /> exports it as a hammer-on.</summary>
    bool LeftHandTap { get; set; }

    int StringIndex { get; set; }
    int Fret { get; set; }
    FractionalPosition Sustain { get; set; }
    MuteType Mute { get; set; }
    HopoType Hopo { get; set; }
    HarmonicType Harmonic { get; set; }
    BassPickingType BassPicking { get; set; }
    bool Vibrato { get; set; }
    int VibratoStrength { get; set; }
    bool Tremolo { get; set; }
    bool LinkNext { get; set; }
    int? SlideTo { get; set; }
    bool UnpitchedSlide { get; set; }
    ObservableCollection<BendValue> BendValues { get; set; }

    /// <summary>
    ///     A pick scrape (Guitar Pro's "pick slide"): the pick is dragged along the string from <see cref="Fret" /> to
    ///     <see cref="SlideTo" />, kept as an unpitched slide. Rocksmith has no such mark; <see cref="RocksmithMarks" />
    ///     exports it as tap, tremolo, unpitched slide and ignore, with no fret-hand mute.
    /// </summary>
    bool PickScrape { get; set; }
}
