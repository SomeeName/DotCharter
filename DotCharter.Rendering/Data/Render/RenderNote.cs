namespace DotCharter.Rendering.Data.Render;

public struct RenderNote
{
    public double Time;
    public double Sustain;
    public int BendOffset;
    public NoteFlags Flags;
    public byte StringIndex;
    public byte Fret;
    public byte Mute;
    public byte Hopo;
    public byte Harmonic;
    public byte BassPicking;
    public byte SlideTo;
    /// <summary>The slide-in mark (<c>SlideInDirection</c>): the 2D timeline draws it; the 3D preview shows the
    /// Rocksmith start note instead.</summary>
    public byte SlideIn;
    public int BendCount;
    /// <summary>The bend (steps) this note's tail starts at because a linked sound
    /// ends there (the snapshot's link pass, <c>FrameSnapshot.JoinLinkedTails</c>);
    /// 0 when unlinked.</summary>
    public float BendCarry;
}

public struct RenderChord
{
    public double Time;
    public int TemplateId;
    public int NoteOffset;
    public byte NoteCount;
    public ChordFlags Flags;
}

public struct RenderChordNote
{
    public double Sustain;
    public int BendOffset;
    public NoteFlags Flags;
    public byte StringIndex;
    public byte Fret;
    public byte Mute;
    public byte Hopo;
    public byte Harmonic;
    public byte BassPicking;
    public byte SlideTo;
    /// <summary>The slide-in mark (<c>SlideInDirection</c>), as on <see cref="RenderNote.SlideIn" />.</summary>
    public byte SlideIn;
    public int BendCount;
    /// <summary>The bend (steps) this tail starts at because a linked sound ends
    /// there; 0 when unlinked.</summary>
    public float BendCarry;
}
