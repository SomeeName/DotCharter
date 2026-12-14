# DotCharter.Mcp Agent Guide

The MCP server that lets an AI app read the open chart and propose edits. The only project
that references the MCP SDK (`ModelContextProtocol.Core`). Full guide:
[docs/agents/services/mcp.md](../docs/agents/services/mcp.md).

- References Core, Localization, Services and Tone, never the UI (`AssemblyLayeringTests`).
- Never writes the chart. Proposals go to `ChartProposalHost` (Services); only the charter applies.
- Reads touch the live chart on the UI thread only, through `IMcpOpenChart` and `IUiDispatcher`.
- Arguments decode strictly (`McpJson`); a bad request is refused with a tool error, never repaired.
- One result stays under 40 KB (`McpPaging`; reads with no cursor of their own are paged by
  `McpResultPager`); a request over 256 KB is refused. Change tools take `requestId` (`McpRequestIds`).
- Every tool has a test over the in-memory transport in `DotCharter.Tests/Mcp/`.
- Each tool group registers its tools in its own file in `ToolGroups/` and is pinned in its own file in
  `DotCharter.Tests/Mcp/ToolGroups/` (with the group's byte budget). A new tool touches only its group's
  files and its group's section of mcp.md; never add a tool to the server file itself.
- `McpPipeHost` serves it on a named pipe: its own ACL (current user, network denied), the first
  instance claims the name, one server per bridge. The pipe name is `McpPipeName.cs`, linked in
  from `DotCharter.McpBridge`. Nothing binds a port.
