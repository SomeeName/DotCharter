# DotCharter.McpBridge

The stdio bridge an AI app starts as DotCharter's MCP server (`DotCharter.McpBridge.exe`,
NativeAOT, shipped in `app\`). It copies bytes between its stdin/stdout and the named pipe
the running app opens; the MCP server itself runs in the app (`DotCharter.Mcp`). Full guide:
[docs/agents/services/mcp.md](../docs/agents/services/mcp.md).

- References nothing first-party and no MCP SDK; keep it that way (AOT size, no layering row
  beyond "nothing").
- `McpPipeName.cs` is the one pipe-name rule; `DotCharter.Mcp` compiles it in by link, so the
  app and the bridge can never disagree.
- With no pipe it answers the first request with a JSON-RPC error in plain words and exits
  non-zero (`BridgeExitCode`); it exits when the app closes the pipe.
- Tests start the real exe against an in-test pipe host: `DotCharter.Tests/Mcp/McpPipeBridgeTests`.
