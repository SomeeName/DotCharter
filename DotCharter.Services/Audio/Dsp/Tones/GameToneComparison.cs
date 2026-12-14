namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>One band of the EQ difference: DotCharter's curve minus the game's, in dB (positive: DotCharter has more there).</summary>
public sealed record ToneBandDifference(string Name, double FromHz, double ToHz, double Db);

/// <summary>DotCharter's render with one gear piece left out, and how far it still is from the game.</summary>
public sealed record ToneGearPieceFit(string Piece, ToneSoundMeasures Measures);

/// <summary>How far DotCharter's render with one gear piece left out is from the game, and the share of the gap that closes.</summary>
public sealed record ToneGearPieceResult(string Piece, double Distance, double Explains);

/// <summary>
///     The same tone through DotCharter's rig and through the game, compared: every difference is DotCharter minus the
///     game. <see cref="LevelDb" /> and <see cref="PeakDb" /> are the loudness, <see cref="Eq" /> the difference of the
///     two EQ curves (<see cref="ToneSoundMeasures.Curve" />, so a level difference does not show up as an EQ one),
///     <see cref="CentroidHz" /> the brightness and <see cref="Drive" /> the drive (0 to 1).
///     <para>
///         <see cref="Distance" /> folds them into one number (dB-like: level, the mean EQ difference, and 10 per 0.1 of
///         drive... see <see cref="DistanceBetween" />). For each gear piece DotCharter's rig was also rendered without,
///         <see cref="Pieces" /> says how close that render comes to the game; <see cref="Suspect" /> names the piece
///         whose removal closes at least half the gap, when the gap is worth naming.
///     </para>
/// </summary>
public sealed record GameToneComparison(
    double LevelDb,
    double PeakDb,
    double CentroidHz,
    double Drive,
    IReadOnlyList<ToneBandDifference> Eq,
    double Distance,
    IReadOnlyList<ToneGearPieceResult> Pieces,
    string? Suspect)
{
    /// <summary>A distance below this is a match: no piece is named.</summary>
    public const double MatchDistance = 1.5;

    /// <summary>The share of the gap a piece's removal must close to be named.</summary>
    public const double SuspectShare = 0.5;

    // 0.1 of drive weighs like 1 dB.
    private const double DriveWeight = 10;

    /// <summary>Compares DotCharter's <paramref name="rig" /> render with the <paramref name="game" />'s, and each piece left out.</summary>
    public static GameToneComparison Compare(ToneSoundMeasures rig, ToneSoundMeasures game, IReadOnlyList<ToneGearPieceFit> without)
    {
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(without);
        var distance = DistanceBetween(rig, game);
        var pieces = without.Select(p => Fit(p, game, distance)).ToList();
        var best = pieces.OrderByDescending(p => p.Explains).FirstOrDefault();
        var suspect = distance >= MatchDistance && best is not null && best.Explains >= SuspectShare ? best.Piece : null;
        var (rigCurve, gameCurve) = (rig.Curve(), game.Curve());
        return new GameToneComparison(
            Math.Round(rig.RmsDb - game.RmsDb, 2),
            Math.Round(rig.PeakDb - game.PeakDb, 2),
            Math.Round(rig.CentroidHz - game.CentroidHz, 1),
            Math.Round(rig.Drive - game.Drive, 3),
            [.. rigCurve.Zip(gameCurve, (r, g) => new ToneBandDifference(r.Name, r.FromHz, r.ToHz, Math.Round(r.LevelDb - g.LevelDb, 2)))],
            Math.Round(distance, 2),
            pieces,
            suspect);
    }

    private static ToneGearPieceResult Fit(ToneGearPieceFit piece, ToneSoundMeasures game, double distance)
    {
        var d = DistanceBetween(piece.Measures, game);
        return new ToneGearPieceResult(piece.Piece, Math.Round(d, 2), distance > 0 ? Math.Round(Math.Clamp(1 - d / distance, -1, 1), 2) : 0);
    }

    /// <summary>
    ///     How different two clips sound, in dB-like units: the RMS level difference, plus the mean absolute EQ curve
    ///     difference, plus 10 times the drive difference.
    /// </summary>
    public static double DistanceBetween(ToneSoundMeasures a, ToneSoundMeasures b)
    {
        var eq = a.Curve().Zip(b.Curve(), (x, y) => Math.Abs(x.LevelDb - y.LevelDb)).DefaultIfEmpty(0).Average();
        return Math.Abs(a.RmsDb - b.RmsDb) + eq + DriveWeight * Math.Abs(a.Drive - b.Drive);
    }
}
