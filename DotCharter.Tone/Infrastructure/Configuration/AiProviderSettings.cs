// Persisted AI provider settings. They sit in DotCharter.Tone (not DotCharter.Tone.Ai)
// because RigConfig stores them; the namespace stays DotCharter.Tone.Ai so no caller changes.

namespace DotCharter.Tone.Ai;

/// <summary>Which backend answers a tone request.</summary>
public enum AiProviderKind
{
    /// <summary>No provider configured; the feature is hidden/disabled.</summary>
    None = 0,
    /// <summary>Anthropic's Claude through the official <c>Anthropic</c> SDK.</summary>
    Claude = 1,
    /// <summary>Any server speaking the OpenAI chat-completions shape: LM Studio,
    /// Ollama, Codex-style gateways. One implementation, a base URL and a model id.</summary>
    OpenAiCompatible = 2,
    /// <summary>RESERVED for a bundled, downloadable local model (not implemented in
    /// v0.55; the Settings UI may show it as "coming later"). Keeping the value
    /// pinned means a config written by a later build round-trips today.</summary>
    BuiltIn = 3,
    /// <summary>The Claude Code CLI already installed on this machine, driven
    /// headless as a child process. No API key: the binary answers under the user's
    /// OWN Claude Code login, so a request counts against that Pro/Max
    /// subscription's usage. OPT-IN and never a default — see
    /// <c>docs/agents/services/ai.md</c> § Claude Code (local CLI).</summary>
    ClaudeCli = 4,
    /// <summary>The OpenAI Codex CLI installed on this machine, driven headless
    /// (<c>codex exec</c>) under the user's OWN Codex login. No API key, OPT-IN,
    /// same terms as <see cref="ClaudeCli" />. APPENDED: the ordinal is persisted.</summary>
    CodexCli = 5,
}

/// <summary>Persisted, non-secret provider settings. The API key never lives here —
/// see <c>IAiSecretStore</c>.</summary>
/// <param name="Kind">Which backend answers.</param>
/// <param name="ModelId">The model id, verbatim.</param>
/// <param name="BaseUrl">Base URL for an OpenAI-compatible server; null otherwise.
/// <para><b><see cref="AiProviderKind.ClaudeCli" /> REUSES this field</b> as an
/// optional absolute path to the <c>claude</c> executable, for a machine where the
/// binary is not on <c>PATH</c>. Null there means "search PATH", which is the normal
/// case. The field is reused rather than added to because the record is persisted in
/// <c>AppConfig.Ai</c> and a fourth positional property would have to be additive
/// anyway; one optional "where is it" string per provider is the shape both users of
/// it want. It is NOT a URL for that kind and nothing may parse it as one.</para></param>
/// <param name="UseLibraryTones">Whether the designer may ground a request in the
/// Rocksmith tones of the song in the player's own library (grounding stage 2).
/// Default TRUE, and ADDITIVE with a default so a config written before it takes
/// the feature ON rather than silently losing it.</param>
/// <param name="WebResearch">Whether a provider that CAN search the web (the Claude
/// Code and Codex CLIs) may look a named song's recorded rig up before designing
/// (<c>ToneDesignResearch</c>). Default FALSE: the model reads text a project file may carry
/// and a model with web tools can be steered into fetching an address, so the player opts in.
/// The API providers ignore it, and the lanes that print project text into a prompt
/// (<c>AiProviderResolution.Create</c>) force it off.</param>
/// <param name="Effort">How hard the model reasons before it answers:
/// <see cref="AiReasoningEffort.Default" /> sends nothing and leaves it to the
/// provider. ADDITIVE with a default, so a config written before it reads as
/// Default — the behaviour every earlier build had. Each provider maps it through
/// <c>AiReasoning</c>.</param>
public sealed record AiProviderSettings(
    AiProviderKind Kind,
    string ModelId,
    string? BaseUrl,
    bool UseLibraryTones = true,
    bool WebResearch = false,
    AiReasoningEffort Effort = AiReasoningEffort.Default)
{
    public static AiProviderSettings Disabled { get; } = new(AiProviderKind.None, "", null);
    /// <summary>A provider is chosen and has what it needs to be asked. The Codex
    /// CLI is the one kind with no required model id: empty means "the CLI's own
    /// default for that login".</summary>
    public bool IsEnabled => Kind != AiProviderKind.None
                             && (Kind == AiProviderKind.CodexCli || !string.IsNullOrWhiteSpace(ModelId));
}

/// <summary>
/// How hard the model reasons before it answers, chosen in Settings ▸ AI.
///     <c>Default</c> sends NOTHING, which is what every build before it did: the
///     provider's own default (adaptive on the Claude API, the CLI's own on Claude Code,
///     <c>medium</c> on Codex, nothing on an OpenAI-compatible server). The ordinals are
///     persisted by NAME (the config's string-enum converter), so a new member appends.
/// </summary>
public enum AiReasoningEffort
{
    Default = 0,
    Low = 1,
    Medium = 2,
    High = 3
}
