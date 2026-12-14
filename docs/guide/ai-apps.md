# AI apps: let Claude read your chart and propose edits

DotCharter can let an AI app on your computer, such as Claude Code or Claude Desktop, read the chart
you have open and propose changes to it. The AI never writes the chart itself. Every proposal waits
in the Issues tab until you apply it or reject it, and an applied proposal is one undo step.

It works on this computer only. There is no network port and no password: the AI app starts a small
helper, `DotCharter.McpBridge.exe`, which talks to the running DotCharter.

## Turn it on

1. Open **Settings ▸ Online & AI ▸ AI apps (MCP)**.
2. Switch on **Let AI apps read the open chart and propose edits**, then press **Save changes**.
3. The status line says whether AI apps are off, whether DotCharter is waiting for one, and which
   apps are connected, by name. **Disconnect all** closes every connection. Switching the setting off
   closes them too.

## Connect Claude Code

Press **Copy for Claude Code** and run the copied line in a terminal. It looks like this, with the
real path of your DotCharter install:

```
claude mcp add dotcharter -- "C:\Program Files\DotCharter\app\DotCharter.McpBridge.exe"
```

Then start Claude Code and ask it about the open chart, for example "propose fingering for
measures 12 to 20".

## Connect Claude Desktop

Press **Copy for Claude Desktop**. Add the copied block to `claude_desktop_config.json` (Claude
Desktop: **Settings ▸ Developer ▸ Edit Config**) and restart Claude Desktop. The block looks like this:

```json
{
  "mcpServers": {
    "dotcharter": {
      "command": "C:\\Program Files\\DotCharter\\app\\DotCharter.McpBridge.exe"
    }
  }
}
```

If the file already has an `mcpServers` section, add only the `dotcharter` entry to it.

## What an AI app can do

- **Read** the open chart: arrangements, notes, chords, hand shapes, hand positions, sections,
  phrases and the checker's findings. It can also read the project's tones, which arrangement uses which,
  and the list of gear DotCharter knows. It never reads your Rocksmith install.
- **Read your charting rules**: the ones you set in Settings ▸ Charting rules, and your notes there.
  They are yours, the same for every chart, and never saved in a project.
- **Compare** all arrangements together: an overview of each (difficulty, repeated and linked measures,
  findings), and where they disagree on sections, phrases, tone changes, chord names or hand positions, or
  what changes from one arrangement to another. Comparing never changes the chart.
- **Propose** hand positions, fingering, chord names, or sections and phrases. DotCharter checks
  every proposal with its own rules first. A proposal that would add a new finding, or that quotes a
  note or chord the chart doesn't have, is refused, and the AI is told why.

- **Propose tones**: a new tone, changes to one (down to a single knob), a new key, deleting a tone nothing uses,
  or which tones an arrangement's base and slots A to D hold. Gear, knobs and ranges must be ones Rocksmith has.
  A tone that is in use can't be deleted, and the AI is told where it is used.

## Review a proposal

Proposals show at the top of the Inspector's **Issues** tab, in a block called **AI proposals**. The
block is only there while something waits. When a proposal arrives, the status bar says so, for
example "Claude Code proposed fingering for m. 12–20".

- **Click a row** to go to that part of the chart. The sounds it would change are marked on the
  timeline.
- A **tone** row says what changes, for example "Volume: -12 dB → -9 dB". Hover over it for the full list.
  Clicking it doesn't move you, because a tone has no place in the chart.
- **Apply** writes the proposal into the chart as one undo step. **Ctrl+Z** takes it back like any
  other edit.
- **Reject** throws the proposal away. The chart stays as it is.
- To tell the AI why, type a short reason in the box above the rows before you press **Reject** or **Revert**.
  The AI reads it with its proposals, and the box empties again.
- If you edit that part of the chart before you apply, the proposal is **out of date** right away. The row says
  why, and only **Reject** is left. If you undo the edit, the row is current again. Ask the AI to read the chart again and propose once more.
- An applied proposal stays as a row while you can still **Revert** it. **Dismiss** hides one row, and
  **Clear finished** hides them all. That only tidies the list: the chart stays as it is, and the AI still
  sees the proposals in its history.
- Once you edit the places an applied proposal changed, it can no longer be reverted and is folded away. The
  line under the rows says how many there are and shows them again when you click it.
- Click the block's heading to fold it down to one line. A new proposal opens it again. However many rows
  there are, the block never takes more than part of the tab: its rows scroll, and the issues list keeps its room.

If the **Tone designer** is open, close it before you apply a tone proposal. DotCharter asks you to, so that
nothing you are typing there is lost. The proposal keeps waiting.

An AI app can hold at most 25 proposals at once. It can take back its own proposals, but it can never
apply one.
