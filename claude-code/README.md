# Claude Code integration

Claude Code can use DoableStack in two ways. Both go through `ds.exe` to the running app and follow the same rules.

- **[MCP tools](#mcp-tools-ds-mcp)** (`ds mcp`): Claude uses the stack as tools whenever the conversation calls for it. Easiest with DoableStack installed: one command to set up, nothing to copy.
- **[`/ds-*` commands](#ds--commands)**: you type exactly what should happen. They are files from this repository, so they are a second step.

Use either or both.

## Quick start on Windows

Both the Microsoft Store version and the MSI put `ds.exe` on your PATH. In PowerShell (Settings in DoableStack has the first command too, with a *Copy command* button):

```powershell
claude mcp add --scope user doablestack -- ds mcp
claude mcp list
```

`claude mcp list` should show `doablestack: ds mcp - ✓ Connected`. Start a new Claude Code session and ask "what's next?". For the permissions to allow, see [Permissions](#mcp-tools-ds-mcp) below.

This does not add the `/ds-*` commands. To have them as well, download them from this repository, in PowerShell; no clone is needed:

```powershell
$to = "$env:USERPROFILE\.claude\commands"
New-Item -ItemType Directory -Force $to | Out-Null
foreach( $name in 'add', 'later', 'now', 'next', 'stack', 'done', 'wait', 'note', 'place', 'drop', 'edit', 'move' )
{
  Invoke-WebRequest "https://raw.githubusercontent.com/HQJaTu/DoableStack/main/claude-code/commands/ds-$name.md" -OutFile "$to\ds-$name.md"
}
```

Start a new Claude Code session and type `/ds-` to see them. Run it again after an upgrade to get their latest version.

## On a Mac

`ds` is inside the app, because an app from the App Store may not install anything elsewhere. Give Claude Code its full path, in Terminal:

```sh
claude mcp add --scope user doablestack -- /Applications/DoableStack.app/Contents/Helpers/ds.app/Contents/MacOS/ds mcp
claude mcp list
```

The `/ds-*` commands call `ds` by name, so they need a link to it in a folder on your PATH, and the command files:

```sh
mkdir -p ~/.local/bin ~/.claude/commands
ln -s /Applications/DoableStack.app/Contents/Helpers/ds.app/Contents/MacOS/ds ~/.local/bin/ds
cp claude-code/commands/*.md ~/.claude/commands/
```

`ds` answers only while the app is running with a stack open. A task added at another time waits, and is in the Inbox when the app opens your stack. Undo in the panel is `⌘Z`.

## `/ds-*` commands

Twelve commands to use DoableStack without leaving Claude Code (SPEC §7.4, step C1):

| Command | What it does |
|---|---|
| `/ds-add [text]` | Adds a task to the Inbox |
| `/ds-later [text]` | Adds a low-priority finding to the Inbox (shown with ⬇ in the panel) |
| `/ds-now` | Shows what is in #1 Now |
| `/ds-next` | "What's next?": Now and Next with notes, source and link, then offers to start |
| `/ds-stack` | The whole stack, waiting and inbox |
| `/ds-done [T17]` | Marks a task done |
| `/ds-wait [T17] <on whom>` | Moves a task to Waiting |
| `/ds-note [T17] [text]` | Appends a note to a task |
| `/ds-place [T17] now\|parallel\|next\|bottom` | Moves a task, like the panel keys `1` to `4`. Into Now only when you typed the command; a full Now (3 tasks) refuses `parallel` |
| `/ds-drop [T17]` | Drops a task (discards it without doing it) |
| `/ds-edit T17 <new title>` | Changes the title (fix a typo) |
| `/ds-move [T17] up\|down` | One step up or down the stack, like `Alt+↑/↓`. A move that changes what is in Now needs you to have typed it |

A task is named by its short number (`T17`, shown on every row and in every `ds` report). Numbers can be reused after a
wrap, so the change commands re-read the queue first and pass `--expect <word from the title>`: `ds` refuses if the
number now belongs to another task. Each change is journaled as made "via Claude Code", and `Ctrl+Z` in the panel undoes it.
Because they change your queue, Claude Code asks permission the first time you run each (allow it permanently if you like).
They need the app running and are never spooled.

`/ds-add` and `/ds-later` in detail:

- `/ds-add Need to fix SQL urgently` adds the text as typed.
- `/ds-add` with no text makes Claude write a title and notes from what you were just discussing.
- If DoableStack is running, the task appears at once. If not, `ds` leaves it in
  `$env:LOCALAPPDATA\DoableStack\spool` and the app adds it at its next start (it tells you with a balloon).
- `/ds-add` and `/ds-later` land in the Inbox. Only `/ds-place` and `/ds-move` reorder tasks, and anything that changes what is in Now happens only because you typed the command.
- `/ds-now`, `/ds-next` and `/ds-stack` only read, and need the app running (it holds the merged queue); if it is not running they say so.

## One-time setup (per machine)

This is for a clone of this repository. With DoableStack installed, the [quick start](#quick-start-on-windows) is enough.

Commands are for PowerShell. The `dotnet publish` and `Copy-Item` lines use paths relative to the repository root, so start with `cd` to your clone of this repository (a fresh terminal tab opens in your home folder). The PATH line works from anywhere.

1. **Skip this step if you installed DoableStack** (Microsoft Store or MSI): that already put `ds.exe` on your PATH, and a second copy would shadow it. Otherwise publish the command line tool to a folder on your PATH, and add that folder to your user PATH:
   ```powershell
   $bin = "$env:LOCALAPPDATA\DoableStack\bin"
   dotnet publish src/DoableStack.Cli -c Release -o $bin
   $user = [Environment]::GetEnvironmentVariable('Path','User')
   [Environment]::SetEnvironmentVariable("Path", (($user, $bin | Where-Object { $_ }) -join ';'), "User")
   ```
   Open a new terminal, then check with `ds add "test"` (it says Added, or Queued if the app is closed).
2. Copy the commands so they work in every repository (repeat after pulling new commands):
   ```powershell
   New-Item -ItemType Directory -Force "$env:USERPROFILE\.claude\commands" | Out-Null
   Copy-Item claude-code/commands/*.md "$env:USERPROFILE\.claude\commands\"
   ```

The app must be a build that includes the pipe server; restart it with `--replace`.

## How it works

`ds add`, `ds now`, `ds next`, `ds stack`, the change verbs and every MCP tool send one JSON line over the named pipe `DoableStack.Agent.<user>` (current user only). The app validates it,
adds it on the UI thread and replies. The app stays the only writer of the queue. Only `https://` links are kept.

## MCP tools (`ds mcp`)

Besides the commands, `ds.exe` is an MCP server (SPEC §7.4 C4). With it, Claude uses the stack as tools when the
conversation calls for it, without a slash command: "what's next?", "add that to my stack", "mark T15 done".
The commands keep working; use whichever you like.

Set it up once per machine (it needs `ds` on the PATH, which the Microsoft Store version and the MSI do, or step 1 of the one-time setup):

```powershell
claude mcp add --scope user doablestack -- ds mcp
claude mcp list
```

`claude mcp list` should show `doablestack: ds mcp - ✓ Connected`. In a session, `/mcp` lists its tools:

| Tool | What it does |
|---|---|
| `add_to_inbox` | Adds a task to the Inbox (`later: true` for a low-priority finding). Queued when the app is not running |
| `get_now`, `get_next`, `list_stack` | Read Now, Now and Next, or the whole stack |
| `append_note` | Appends a note to a task |
| `mark_done`, `set_waiting`, `place`, `move`, `drop`, `edit` | Change a task, like `/ds-done`, `/ds-wait`, `/ds-place`, `/ds-move`, `/ds-drop`, `/ds-edit` |

The same rules apply as for the commands. Tasks are named by number with an `expect` word from the title. Moving a
task into or out of Now needs `instructed_by_user`, which Claude sets only when you asked for the change. Every
change can be undone with `Ctrl+Z` in the panel. Reads and changes need the app running.

**Permissions.** Claude Code asks the first time each tool is used. The tools that only read or add to the Inbox can
be allowed for good (SPEC §7.4: Claude may read and add on its own). Keep the prompt for the tools that change tasks:
it is the lock. Add these to the `allow` list under `permissions` in `$env:USERPROFILE\.claude\settings.json`:

```json
"mcp__doablestack__get_now", "mcp__doablestack__get_next", "mcp__doablestack__list_stack", "mcp__doablestack__add_to_inbox"
```

In **auto mode** Claude Code does not prompt for a call that matches what you asked for, so "drop T18" runs at once without a prompt (seen 2026-12-19). The prompt then guards only the changes you did not ask for, and DoableStack's own checks still apply: the `expect` word, and Now only with `instructed_by_user`.
