// Projects the chord-template lookup table into a FrameSnapshot behind the identity/version latch, and finds a template by id.
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Rendering.Data;

/// <summary>The chord-template table of a <see cref="FrameSnapshot" />: a full, latched projection
/// (templates are a lookup table, not timeline content). One instance per snapshot.</summary>
internal sealed class ChordTemplateProjector
{
    // Staleness bound for the UNVERSIONED chord-template latch (see
    // UpdateTemplates below) — same reasoning, same quarter second: an
    // in-place template edit changes neither the list instance nor its count.
    private const long TemplateRefreshIntervalMs = 250;

    // --- chord-template projection latch ---------------------------------
    // The table must not be re-projected EVERY frame on BOTH renderers — per
    // template a struct build plus 8x GetFret + 8x GetFinger DICTIONARY
    // lookups — while templates only ever change on a chart edit.
    //
    // Identity + Count alone is NOT a sound latch here, because the editing
    // verbs mutate templates IN PLACE without replacing the list or changing
    // its length: FingeringGenerationService writes template.Frets/.Fingers,
    // ArrangementAutoFixService clamps template.Frets[s] up to the capo,
    // ChartSpacingEnforcer and DoubleStopChordNames assign template.Name,
    // RefretService replaces template.Fingers wholesale. So:
    //   * a VERSIONED context (SnapshotUpdateContext.TemplatesVersion >= 0)
    //     latches EXACTLY — the caller promises a bump accompanies every
    //     template change, the same contract SelectionVersion carries;
    //   * an UNVERSIONED context (the default -1, what every caller passes
    //     today) latches on identity + count under the same 250 ms staleness
    //     bound the sticky-event cache above uses for exactly this reason.
    //     60 Hz -> 4 Hz, and an in-place edit still lands within a quarter
    //     second.
    // Templates is id-indexed, so a skipped rebuild leaves it byte-identical.
    private object? _templatesRef;
    private int _templatesCount = -1;
    private long _templatesVersion = -1;
    private long _templatesTick;

    /// <summary>
    ///     Test seam: monotonic millisecond source for the unversioned template
    ///     latch's staleness bound. Production leaves this null and the latch
    ///     reads <see cref="Environment.TickCount64" />.
    /// </summary>
    internal Func<long>? Clock;

    // Deliberately NOT windowed: templates are a lookup table, not timeline
    // content — renderers resolve a template through
    // FindTemplateIndex (by Id), so the table keeps every template. Count scales with
    // unique chord shapes (bounded, ~100s), not with song length.
    internal unsafe void UpdateTemplates(FrameSnapshot snap, SnapshotUpdateContext ctx)
    {
        var activeTemplates = ctx.ActiveTemplates;
        var version = ctx.TemplatesVersion;
        var now = Clock?.Invoke() ?? Environment.TickCount64;
        var sameTable = ReferenceEquals(activeTemplates, _templatesRef)
                        && activeTemplates.Count == _templatesCount
                        && version == _templatesVersion;
        if (sameTable && (version >= 0 || now - _templatesTick < TemplateRefreshIntervalMs))
            return;

        _templatesRef = activeTemplates;
        _templatesCount = activeTemplates.Count;
        _templatesVersion = version;
        _templatesTick = now;

        snap.TemplateCount = activeTemplates.Count;
        FrameSnapshot.EnsureCapacity(ref snap.Templates, snap.TemplateCount);
        for (var i = 0; i < snap.TemplateCount; i++)
        {
            var t = activeTemplates[i];
            // ChordTemplate.IsArpeggio, never `t.Arpeggio`: two flags spell
            // arpeggio and the import paths set different ones. Every renderer
            // downstream reads a FOLDED answer — this `RenderChordTemplate.Arpeggio`
            // (3D brackets) or `RenderHandShape.IsArpeggio` (the 2D bar), both
            // projected from IsArpeggio in this file.
            var rct = new RenderChordTemplate
            { Id = t.Id, Name = t.Name, Arpeggio = t.IsArpeggio };
            for (var s = 0; s < 8; s++)
            {
                rct.Frets[s] = (sbyte)t.GetFret(s);
                rct.Fingers[s] = (sbyte)t.GetFinger(s);
            }

            snap.Templates[i] = rct;
        }
    }

    /// <summary>
    ///     The template whose <c>Id</c> is <paramref name="templateId" />, or null for
    ///     the <c>-1</c> sentinel and an id no template carries. Keyed on the ID, as
    ///     the validator's <c>HandShapeTemplate</c> lookup is, so a bar's name and its
    ///     D09 finding agree; the position is tried first because ids are
    ///     contiguous in practice, so the scan only runs for a chart whose ids are
    ///     not. Allocation-free: indexed, no enumerator.
    /// </summary>
    internal static ChordTemplate? FindTemplate(IList<ChordTemplate> templates, int templateId)
    {
        if (templateId < 0) return null;
        if (templateId < templates.Count && templates[templateId].Id == templateId) return templates[templateId];
        for (var i = 0; i < templates.Count; i++)
        {
            if (templates[i].Id == templateId)
                return templates[i];
        }

        return null;
    }
}
