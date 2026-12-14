using DotCharter.Services.Audio.StemSeparation;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Tests.Services.Audio;

public sealed class StemFolderBackupTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-stem-backup-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    [Fact]
    public void Open_ListsTheWavsAlreadyInTheFolder_ByName()
    {
        Write("vocals.wav", "old vocals");
        Write("drums.wav", "old drums");
        Write("notes.txt", "not a stem");

        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());

        Assert.Equal(["drums", "vocals"], folder.Existing.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(folder.BackedUp);
    }

    [Fact]
    public void Open_OnAFolderThatDoesNotExist_ListsNothing()
    {
        var folder = StemFolderBackup.Open(Path.Combine(_dir, "missing"), new FakeAppLogger());

        Assert.Empty(folder.Existing);
    }

    [Fact]
    public void MoveAside_TakesOnlyTheNamedStemsOutOfTheSeparatorsWay()
    {
        Write("vocals.wav", "old vocals");
        Write("guitar.wav", "old guitar");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());

        folder.MoveAside(["guitar", "not-there"]);

        Assert.False(File.Exists(Path.Combine(_dir, "guitar.wav")));
        Assert.True(File.Exists(Path.Combine(_dir, "vocals.wav")));
        Assert.Equal(["guitar"], folder.BackedUp.Keys);
        Assert.Equal("old guitar", File.ReadAllText(folder.BackedUp["guitar"]));
    }

    [Fact]
    public void Restore_AfterACancel_PutsTheKeptStemsBackAndRemovesTheBackupFolder()
    {
        Write("guitar.wav", "old guitar");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        folder.MoveAside(["guitar"]);

        folder.Restore();

        Assert.Equal("old guitar", File.ReadAllText(Path.Combine(_dir, "guitar.wav")));
        Assert.False(Directory.Exists(Path.Combine(_dir, ".backup")));
    }

    [Fact]
    public void ApplyKept_AStemTheModelProducedItself_IsNeverKeptFromTheOlderSet()
    {
        // #1246: the prompt assumed a 4-stem model, so a 6-stem run kept old guitar and
        // piano stems made from other audio. What the model really produced wins.
        Write("guitar.wav", "old guitar");
        Write("keys.wav", "own keys");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        folder.MoveAside(["guitar", "keys"]);
        Write("guitar.wav", "fresh guitar");
        Write("drums.wav", "fresh drums");
        StemTrack[] produced =
        [
            new() { Name = "guitar", Path = Path.Combine(_dir, "guitar.wav") },
            new() { Name = "drums", Path = Path.Combine(_dir, "drums.wav") },
        ];

        var final = folder.ApplyKept(produced);

        Assert.Equal("fresh guitar", File.ReadAllText(Path.Combine(_dir, "guitar.wav")));
        Assert.Equal("own keys", File.ReadAllText(Path.Combine(_dir, "keys.wav")));
        Assert.Equal(["drums", "guitar", "keys"], final.Select(s => s.Name).Order(StringComparer.Ordinal));
        Assert.Single(final, s => s.Name == "guitar");
        Assert.False(Directory.Exists(Path.Combine(_dir, ".backup")));
        var replaced = Assert.Single(Directory.GetDirectories(_dir, "replaced-*"));
        Assert.Equal("old guitar", File.ReadAllText(Path.Combine(replaced, "guitar.wav")));
    }

    [Fact]
    public void ApplyKept_AfterARun_RestoresAStemTheModelDidNotProduce()
    {
        Write("vocals.wav", "old vocals");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        folder.MoveAside(["vocals"]);
        Write("drums.wav", "fresh drums");
        StemTrack[] produced =
        [
            new() { Name = "drums", Path = Path.Combine(_dir, "drums.wav") },
        ];

        var final = folder.ApplyKept(produced);

        Assert.Equal("old vocals", File.ReadAllText(Path.Combine(_dir, "vocals.wav")));
        Assert.Equal("fresh drums", File.ReadAllText(Path.Combine(_dir, "drums.wav")));
        Assert.Equal(["drums", "vocals"], final.Select(s => s.Name).Order(StringComparer.Ordinal));
        Assert.Single(final, s => s.Name == "vocals");
        Assert.False(Directory.Exists(Path.Combine(_dir, ".backup")));
    }

    [Fact]
    public void ApplyKept_WithNothingKept_ReturnsWhatTheModelProduced()
    {
        Write("drums.wav", "fresh drums");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        StemTrack[] produced = [new() { Name = "drums", Path = Path.Combine(_dir, "drums.wav") }];

        var final = folder.ApplyKept(produced);

        Assert.Equal(produced, final);
    }

    [Fact]
    public void MoveStaleAside_MovesAMismatchedStemIntoAReplacedFolderAndDeletesNothing()
    {
        Write("piano.wav", "padded piano");
        Write("guitar.wav", "fresh guitar");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        StemLengthMismatch[] stale =
        [
            new("piano", Path.Combine(_dir, "piano.wav"), 255.195, 254.195),
            new("guitar", Path.Combine(_dir, "guitar.wav"), 255.195, 254.195),
        ];

        var move = folder.MoveStaleAside(stale, [new StemTrack { Name = "guitar", Path = Path.Combine(_dir, "guitar.wav") }]);

        Assert.Equal(["piano"], move.Moved);
        Assert.Empty(move.Failed);
        Assert.False(File.Exists(Path.Combine(_dir, "piano.wav")));
        Assert.StartsWith(Path.Combine(_dir, "replaced-"), move.Folder);
        Assert.Equal("padded piano", File.ReadAllText(Path.Combine(move.Folder!, "piano.wav")));
        Assert.True(File.Exists(Path.Combine(_dir, "guitar.wav")));
    }

    [Fact]
    public void MoveStaleAside_LeavesAStemInPlaceAndReportsItWhenItCannotBeMoved()
    {
        Write("piano.wav", "padded piano");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());
        StemLengthMismatch[] stale = [new("piano", Path.Combine(_dir, "piano.wav"), 255.195, 254.195)];

        StaleStemMove move;
        using (new FileStream(Path.Combine(_dir, "piano.wav"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            move = folder.MoveStaleAside(stale, []);
        }

        Assert.Equal(["piano"], move.Failed);
        Assert.Empty(move.Moved);
        Assert.Equal("padded piano", File.ReadAllText(Path.Combine(_dir, "piano.wav")));
    }

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(_dir, name), content);

    [Fact]
    public void MoveAside_AbortsWhenTheBackupDirectoryCannotBeCreated()
    {
        Write("guitar.wav", "keep guitar");
        Write(".backup", "blocks directory creation");
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());

        Assert.ThrowsAny<IOException>(() => folder.MoveAside(["guitar"]));

        Assert.Equal("keep guitar", File.ReadAllText(Path.Combine(_dir, "guitar.wav")));
    }

    [Fact]
    public void MoveAside_RollsBackEarlierMovesWhenALaterStemCannotBeBackedUp()
    {
        Write("guitar.wav", "keep guitar");
        Write("piano.wav", "keep piano");
        Directory.CreateDirectory(Path.Combine(_dir, ".backup", "piano.wav"));
        var folder = StemFolderBackup.Open(_dir, new FakeAppLogger());

        var failure = Record.Exception(() => folder.MoveAside(["guitar", "piano"]));
        Assert.True(failure is IOException or UnauthorizedAccessException);

        Assert.Equal("keep guitar", File.ReadAllText(Path.Combine(_dir, "guitar.wav")));
        Assert.Equal("keep piano", File.ReadAllText(Path.Combine(_dir, "piano.wav")));
    }
}
