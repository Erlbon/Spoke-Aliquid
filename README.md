# Spoke-Aliquid

The file search for [Roda](https://github.com/Erlbon/Roda): it reads the NTFS file table of a PC's drives directly,
follows their change journals, and finds files and folders by name as you type. *Aliquid* is Latin for
"something"; it was called Spoke-Indago until 23 December 2026. Like every Roda Spoke, it has a repository and a licence of its own: Apache 2.0. The one work by others it carries, the Jost typeface (SIL Open Font License 1.1), is in `THIRD-PARTY-NOTICES.md`.

It never writes to a volume or changes a file of yours. What it does write: the copies you ask for (with `copy-log.txt` beside them), the czkawka work folder that Roda names with `--work` (czkawka's `<Finder>.json` and `folders.txt`, the folders you picked in "Find duplicates"), and, once you turn fast search on, the protected copy of the helper in `%ProgramFiles%\Roda\SearchHost`. The files you tick in "Find duplicates" are moved to the Recycle Bin.

| Part | What it is |
|---|---|
| `Aliquid.Engine` | The engine, a .NET 10 library: the NTFS file-table reader and change-journal follower (`Ntfs`), the index in memory, queries, the folder walk for drives without NTFS (or whose file table cannot be read), the copy service, and the pipe |
| `RodaSearchHost.exe` (`Aliquid.Host`) | The background helper. It starts at logon with the highest rights, through the Task Scheduler task "Roda search", keeps the internal drives' index and answers over a pipe that only the signed-in user can open. No window |
| `RodaFind.exe` (`Aliquid.Find`) | The "Find files" window: search, then open a file, open its folder or copy the found files |
| `RodaFind.exe --duplicates` | The "Find duplicates" window: duplicates, empty folders and broken files, found by `czkawka_cli` (below); what you tick goes to the Recycle Bin |
| `Aliquid.Tests` | The engine's tests. They need no administrator rights: the NTFS tests read a small file table made up in memory |

**Where the helper runs from.** The task starts the helper with administrator rights and no prompt, so the task never
names the copy beside Roda, which the user's own programs can write. Turning fast search on (one UAC yes) copies the
helper, its libraries and the .NET runtime it loads to `%ProgramFiles%\Roda\SearchHost`, which only administrators and
SYSTEM can write, checks the copy, and points the task there (`HelperPlace`, `Aliquid.Host/Program.cs`). Turning it off
removes the task and the copy. A task made before this (Roda card 2825, 12 Dec 2026) is moved over without a prompt
the next time it runs; `RodaSearchHost.exe --after-update`, run by Roda's setup, runs it at once.

## Where it came from

The search was written inside Roda (`src/Roda.Search`, `src/Roda.Search.Host`, `src/Roda.Find` and their tests,
from 3 Dec 2026, Roda's item 4c, cards 821-833) and moved here on 11 Dec 2026. The code is unchanged apart from:

- the namespaces: `Roda.Search` is now `Aliquid.Engine`, `Roda.Search.Host` is `Aliquid.Host`, `Roda.Find` is
  `Aliquid.Find`;
- the PE build's switch: `ALIQUID_PE` in place of Roda's `RODAPE`;
- `RodaFind` has its own copy of Roda's theme-name rules (`ThemeNames.cs`), which it used to compile in from Roda.

Comments still give Roda's dates and card numbers: the decisions behind them are in Roda's `docs/ROADMAP.md`.

**The names on the PC stay Roda's**: `RodaSearchHost.exe`, `RodaFind.exe`, the task "Roda search", the pipe and its
mutex. A PC where Roda already set up the helper keeps working.

## How Roda uses it

As separate programs. Roda loads none of this code: it starts `RodaFind.exe` and `RodaSearchHost.exe`, and asks the
helper over the pipe. A release of Aliquid can therefore be put in place without a new Roda. Between the two:

| What | Where |
|---|---|
| The pipe `Roda.Search.<user's SID>` | One JSON line each way (`SearchPipe.cs`, `SearchQuery.cs`). The helper that answers can be older than the Roda or the window that asks, so fields are added, never renamed or removed |
| `RodaFind.exe` | `--query <text>`, `--theme-file <Roda theme .xaml>`, and the "Find duplicates" arguments below. Without `--theme-file` it reads the theme from Roda's `settings.json` itself (`FindTheme.cs`), as when Ianitor's panel starts it; without Roda it keeps its own dark colours |
| `RodaSearchHost.exe` | `--install <user>` (as administrator), and `--after-update`, whose exit code 3 means the protected copy is another version and `--install` renews it |
| `part.json` | The channel these rules make up, and the oldest Roda that follows them. A change that breaks them needs a new channel number |

Roda's setup carries a starting copy of both programs, built from the git submodule `Spokes/Spoke-Aliquid`, so search
works on a new or offline PC. Roda's Spokes page puts a newer release in a folder of its own, and Roda runs whichever
of the two is newer.

## Find duplicates and czkawka

Since 16 Dec 2026 (Roda cards 3290B-3296A), `RodaFind.exe --duplicates --czkawka <czkawka_cli.exe> --work <folder>
[--drive X:\]` opens the "Find duplicates" window. It finds duplicate files, empty folders and broken files with
[czkawka](https://github.com/qarmin/czkawka)'s command-line program, `czkawka_cli` (MIT), which Aliquid starts as a
program of its own and whose JSON it reads (`Czkawka.cs`). This repository carries no czkawka code: Roda fetches
`czkawka_cli.exe` through its Spoke Manager and passes its path.

- czkawka is never given its own delete switch. What you tick is moved by Aliquid itself (`RecycleBinMover.cs`), to the
  Recycle Bin only: a file on a drive without one is left where it is, with the reason. Nothing is deleted for good.
- In each group of duplicates every copy but the oldest starts ticked; a group with every copy ticked keeps its oldest.
- It looks in your own folders (Documents, Pictures, Downloads, Desktop, Music, Videos), or with `--drive` in those on
  that drive; a whole drive is looked through without the folders at its root that hold Windows and the installed programs (Windows, Program Files, ProgramData, Windows.old, Recovery and the like: the list `FileIndex.SystemRootFolders`). Other install folders, such as `D:\Games`, are not left out (`DuplicateFolders.cs`).

## Build and test

```powershell
dotnet build Spoke-Aliquid.slnx -p:Platform=x64
dotnet test  Spoke-Aliquid.slnx -p:Platform=x64
```

On Linux or macOS, add `-p:EnableWindowsTargeting=true` to compile; the tests need Windows to run.

**A release.** `pack.ps1` makes `release\Spoke-Aliquid-<version>-win-x64.zip` (both programs with their .NET runtime,
`part.json` and the licences) and its `SHA256SUMS`; the version is in `Directory.Build.props`. Put both files on a GitHub
release tagged `v<version>`.

**The Windows PE build.** `-p:AliquidPE=true` (or Roda's `-p:RodaPE=true`) defines `ALIQUID_PE`: `RodaFind` then runs
the engine inside its window (in Windows PE it runs as SYSTEM, which can read the volumes), shows deleted files on a
tick, copies to the rescue stick and reads the stick's settings first. The helper is not used there.

## Not done yet

- Names of its own on the PC (`Aliquid` in place of `RodaFind` and `RodaSearchHost`) would need Roda's setup to move
  the logon task over, so they wait. Roda's roadmap (2540B) says the Spokes' names carry over to separate programs.
- Planned in Roda's roadmap (section 5): more logic in the search field, and search by picture (pictures that look
  alike, by a 64-bit dHash). The search in the middle of the screen on Alt+Space is built in Roda itself (roadmap
  3ak), since it also searches Roda's programs, clock and machines; it asks this engine for the files.

No third-party code: everything here was written for Roda. czkawka is not carried; it runs as a program of its own.
