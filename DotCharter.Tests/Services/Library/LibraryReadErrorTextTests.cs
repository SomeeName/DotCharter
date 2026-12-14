using DotCharter.Services.Infrastructure.Psarc;
using DotCharter.Services.Library;

namespace DotCharter.Tests.Services.Library;

/// <summary>
///     A package refused for want of keys says the keys were removed when the
///     user had set them before, and the start notice appears only then. Every case
///     runs on no keys at all (an empty section), never real or synthetic key values.
/// </summary>
public sealed class LibraryReadErrorTextTests
{
    private sealed class Refused(string key) : IOException("This package can't be read."), ILibraryReadError
    {
        public string ResourceKey => key;
    }

    [Fact]
    public void A_refusal_after_the_keys_were_removed_names_the_removal()
    {
        using var _ = TestRocksmithKeys.UseNoKeys();
        using var __ = RocksmithKeys.UseRemovedForTesting(true);

        var text = LibraryReadErrorText.Describe(new Refused(LibraryReadErrorText.UnreadableKey), FakeLocalization.KeysOnly());

        Assert.Equal(LibraryReadErrorText.KeysRemovedKey, text);
        Assert.Equal(LibraryReadErrorText.KeysRemovedNoticeKey, LibraryReadErrorText.KeysRemovedNotice(FakeLocalization.KeysOnly()));
    }

    [Fact]
    public void A_wrapped_refusal_is_found()
    {
        using var _ = TestRocksmithKeys.UseNoKeys();
        using var __ = RocksmithKeys.UseRemovedForTesting(true);

        var wrapped = new InvalidOperationException("outer", new Refused(LibraryReadErrorText.UnreadableKey));

        Assert.Equal(LibraryReadErrorText.KeysRemovedKey, LibraryReadErrorText.Describe(wrapped, FakeLocalization.KeysOnly()));
    }

    [Fact]
    public void Without_a_removal_the_plain_message_and_no_notice()
    {
        using var _ = TestRocksmithKeys.UseNoKeys();
        using var __ = RocksmithKeys.UseRemovedForTesting(false);

        Assert.Equal(LibraryReadErrorText.UnreadableKey,
            LibraryReadErrorText.Describe(new Refused(LibraryReadErrorText.UnreadableKey), FakeLocalization.KeysOnly()));
        Assert.Null(LibraryReadErrorText.KeysRemovedNotice(FakeLocalization.KeysOnly()));
    }

    [Fact]
    public void Other_refusals_and_plain_errors_keep_their_own_text()
    {
        using var _ = TestRocksmithKeys.UseNoKeys();
        using var __ = RocksmithKeys.UseRemovedForTesting(true);

        Assert.Equal("DcSong_Corrupt", LibraryReadErrorText.Describe(new Refused("DcSong_Corrupt"), FakeLocalization.KeysOnly()));
        Assert.Equal("boom", LibraryReadErrorText.Describe(new IOException("boom"), FakeLocalization.KeysOnly()));
    }

    [Fact]
    public void The_new_messages_are_in_every_language_and_name_no_game()
    {
        foreach (var culture in new[] { "", ".de-DE", ".ja-JP" })
        {
            var values = System.Xml.Linq.XDocument.Load(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Localization", $"Resources{culture}.resx"))
                .Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value"));
            foreach (var key in new[] { LibraryReadErrorText.KeysRemovedKey, LibraryReadErrorText.KeysRemovedNoticeKey })
            {
                var value = values.GetValueOrDefault(key);
                Assert.False(string.IsNullOrWhiteSpace(value), $"{key} is missing from Resources{culture}.resx");
                Assert.Contains("appconfig.json", value, StringComparison.Ordinal);
                Assert.DoesNotContain("Rocksmith", value, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
