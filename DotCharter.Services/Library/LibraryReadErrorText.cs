using DotCharter.Localization;
using DotCharter.Services.Infrastructure.Psarc;

namespace DotCharter.Services.Library;

/// <summary>
///     What the user reads when a package or song is refused: the refusal's own resx
///     message (<see cref="ILibraryReadError" />), else the exception's text. When the
///     package was refused for want of keys the user HAD set before
///     (<see cref="RocksmithKeys.WereRemoved" />), the message says the keys were
///     removed and where to put them back, never the keys themselves.
/// </summary>
public static class LibraryReadErrorText
{
    /// <summary>The neutral "can't be read" message a package reader uses for an
    /// encrypted package it has no key for.</summary>
    public const string UnreadableKey = "Library_PackageUnreadable";

    /// <summary>The same refusal when the keys were set before and are gone now.</summary>
    public const string KeysRemovedKey = "Library_PackageKeysRemoved";

    /// <summary>The one-time status-bar notice at start.</summary>
    public const string KeysRemovedNoticeKey = "Status_PackageKeysRemoved";

    /// <summary>The message for <paramref name="ex" /> or the first refusal it wraps.</summary>
    public static string Describe(Exception ex, ILocalizationService localization)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is ILibraryReadError refused) return localization[KeyFor(refused.ResourceKey)];
        }

        return ex.Message;
    }

    /// <summary>The key to show for a refusal's <paramref name="resourceKey" />.</summary>
    public static string KeyFor(string resourceKey) =>
        string.Equals(resourceKey, UnreadableKey, StringComparison.Ordinal) && RocksmithKeys.WereRemoved
            ? KeysRemovedKey
            : resourceKey;

    /// <summary>The start notice, or null when the keys were not removed.</summary>
    public static string? KeysRemovedNotice(ILocalizationService localization) =>
        RocksmithKeys.WereRemoved ? localization[KeysRemovedNoticeKey] : null;
}
