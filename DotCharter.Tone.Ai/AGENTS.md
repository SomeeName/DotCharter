# DotCharter.Tone.Ai Agent Guide

The AI tone designer's provider clients, split out of `DotCharter.Tone` (#1692): the Claude API
(`ClaudeToneModel`, Anthropic SDK), the Claude Code and Codex CLIs, OpenAI-compatible servers, the
design service and prompt builders, and `DpapiAiSecretStore`. Namespace `DotCharter.Tone.Ai`.

- References Core, Localization and Tone only. NEVER Services or UI (`AssemblyLayeringTests`).
  `DotCharter.Tone` must not reference this project, the Anthropic SDK or any network package.
- `AiProviderSettings`, `AiProviderKind` and `AiReasoningEffort` stay in `DotCharter.Tone`
  (`Infrastructure/Configuration/AiProviderSettings.cs`, same namespace) because `RigConfig` stores
  them; moving them here would make a cycle.
- Users: Services (`Ai/Match`), Presentation (Settings), Tone.UI, UI and RigLab.
- Behaviour, providers and prompts: [docs/agents/services/ai.md](../docs/agents/services/ai.md).
