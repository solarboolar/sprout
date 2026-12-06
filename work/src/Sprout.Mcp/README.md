# Sprout.Mcp

An optional, local [MCP](https://modelcontextprotocol.io/) server that lets an AI agent
such as Claude Code ask Sprout how the PC is doing ("why is my PC slow?").

It is deliberately small:

- **Read-only.** It reads one file, `%LocalAppData%\Sprout\status.json`, which the Sprout
  app writes while *local sharing* is turned on in its settings (off by default). It cannot
  quit apps, delete files or change settings. Fixes stay in Sprout's own window, where the
  user confirms them.
- **Local.** It talks to the agent over stdio. It opens no ports and makes no network calls.
- **Light.** It only runs while the agent has it open, and reads the file when a tool is called.

## Tools

| Tool | Arguments | Answers |
|---|---|---|
| `get_status` | none | Mood, what the mood means, one-line summary, the app most responsible (if any), the four vitals, and how old the reading is |
| `get_top_apps` | `limit` (1 to 50, default 10), `sortBy` (`"memory"` or `"cpu"`, default `"memory"`) | The apps using the most memory or CPU |
| `get_mood_history` | `hours` (1 to 24, default 24) | Each stretch of time with its mood, plus total time and share per mood |

Answers are JSON in the same spelling as `status.json` (`StatusDocument` in
`Sprout.Core/Sharing`). For example, `get_status`:

```json
{
  "plantName": "Fern",
  "mood": "wilted",
  "moodMeaning": "Memory is running out.",
  "summary": "Memory is nearly full. Pixel Studio is using the most.",
  "culprit": {
    "name": "Pixel Studio",
    "executablePath": "C:\\Program Files\\Pixel Studio\\pixelstudio.exe",
    "why": "Using 9.8 GB of memory"
  },
  "vitals": [
    { "vital": "memory", "level": "bad", "reason": "0.9 GB free of 16 GB" },
    { "vital": "heat", "level": "watch", "reason": "CPU at 71%" },
    { "vital": "battery", "level": "normal", "reason": "Plugged in" },
    { "vital": "space", "level": "normal", "reason": "212 GB free of 512 GB" }
  ],
  "updatedAt": "2026-03-14T10:15:00+00:00",
  "ageSeconds": 20
}
```

When there is nothing trustworthy to report, every tool answers with a plain sentence
instead of JSON, and never with old numbers:

| Situation | Answer starts with |
|---|---|
| No status file | `Sprout isn't running or sharing is off.` |
| File not updated for more than 5 minutes | `Sprout isn't running or sharing is off. The last status Sprout wrote is from ...` |
| File damaged or not a status file | `Sorry, Sprout's status file at ... couldn't be read just now.` |
| File written by a newer Sprout | `Sprout's status file was written by a newer version of Sprout ...` |

The 5-minute limit assumes the app rewrites `status.json` at least once a minute while it
runs; it lives in `StatusReader.DefaultStaleAfter`.

## Register it with Claude Code

Build it once (from the repository's `work` folder):

```powershell
dotnet build src/Sprout.Mcp -c Release
```

Then tell Claude Code where it is. Use the full path on your PC:

```powershell
claude mcp add --scope user sprout -- "D:\Projects\Sprout\work\src\Sprout.Mcp\bin\Release\net10.0\Sprout.Mcp.exe"
```

`--scope user` makes it available in every project; leave it out to add it to the current
project only. Check that it connected with `claude mcp get sprout`, or `/mcp` inside Claude
Code, then ask something like "why is my PC slow?".

To remove it again: `claude mcp remove sprout`.

The same registration as JSON, for a `.mcp.json` file or another MCP client:

```json
{
  "mcpServers": {
    "sprout": {
      "command": "D:\\Projects\\Sprout\\work\\src\\Sprout.Mcp\\bin\\Release\\net10.0\\Sprout.Mcp.exe",
      "args": []
    }
  }
}
```

If you'd rather not use the `.exe`, `dotnet "<same folder>\Sprout.Mcp.dll"` starts the same
server.

## Reading a different file

Set `SPROUT_STATUS_FILE` to make the server read another status file instead of the one in
`%LocalAppData%\Sprout`. The tests use this, and it is handy for trying the server with a
sample file before the app can write one:

```powershell
claude mcp add --scope user --env SPROUT_STATUS_FILE=C:\Temp\status.json --transport stdio sprout-sample -- "D:\Projects\Sprout\work\src\Sprout.Mcp\bin\Release\net10.0\Sprout.Mcp.exe"
```

## Trying it by hand

The server reads one JSON-RPC message per line on stdin and answers on stdout (logs, if any,
go to stderr). Paste these lines after starting `Sprout.Mcp.exe` in a terminal:

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"me","version":"1.0"}}}
{"jsonrpc":"2.0","method":"notifications/initialized"}
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_status","arguments":{}}}
```

Close stdin (Ctrl+Z then Enter on Windows) and the server exits.

## Code and tests

| File | What it is |
|---|---|
| `Program.cs` | Starts the stdio server (official C# SDK, `ModelContextProtocol` package) |
| `StatusReader.cs` | Finds and reads the status file; decides missing / stale / damaged |
| `SproutTools.cs` | The three tools |

Tests are in `work/tests/Sprout.Core.Tests/Mcp/` and run anywhere:
`dotnet test tests/Sprout.Core.Tests`. `StdioServerTests` start the real server process and
talk to it over stdio, including `tools/list`.
