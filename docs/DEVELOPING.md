# Spoke-Aliquid for developers

Back to the [README](../README.md).

## The parts

| Part | What it is |
|---|---|
| `Aliquid.Engine` | The engine, a .NET 10 library: the NTFS file-table reader and change-journal follower (`Ntfs`), the index in memory, queries, the folder walk for drives without NTFS (or whose file table cannot be read), the copy service, and the pipe |
| `RodaSearchHost.exe` (`Aliquid.Host`) | The background helper. It starts at sign-in with the highest rights, through the Task Scheduler task "Roda search". It keeps the internal drives' index and answers over a pipe that only the signed-in user can open. It has no window |
| `RodaFind.exe` (`Aliquid.Find`) | The "Find files" window |
| `RodaFind.exe --duplicates` | The "Find duplicates" window |
| `Aliquid.Tests` | The engine's tests. They need no administrator rights: the NTFS tests read a small file table made up in memory |

The engine never writes to a volume directly.

## Where the helper runs from

The task starts the helper with administrator rights and no prompt. So the task never names the copy beside Roda, because
the user's own programs can write there.

- **Turning fast file search on** (one UAC prompt) is done by Roda, also from the window's button. Windows' own PowerShell
  downloads this version's `Spoke-Aliquid-<version>-helper.zip` from GitHub, checks it against `SHA256SUMS` and unpacks it to
  `%ProgramFiles%\Roda\SearchHost` (Roda's `ProtectedFolder.cs`). Only administrators and SYSTEM can write there. The copy
  there then makes the task (`--install`). So a version that is not a release on GitHub cannot be turned on.
- **Turning it off** removes the task and the copy, with Windows' own commands (`HostControl.TurnOff`).
- **Nothing beside the window or Roda is started as administrator.** Any program of the user's could swap it just before
  the yes to Windows' question.
- **Roda 0.4.2091 and older** start `--install` from the folder Aliquid runs from, and that copies the files itself
  (`HelperPlace`).
- **A task from before 12 December 2026** still names the old place. It moves over without a prompt the next time it
  runs. `RodaSearchHost.exe --after-update`, which Roda's setup runs, starts it at once.

## How Roda uses it

Roda uses separate programs and loads none of this code. It starts `RodaFind.exe` and `RodaSearchHost.exe`, and asks the
helper over the pipe. So a new release of Spoke-Aliquid does not need a new Roda. These are the rules between the two:

| What | Rule |
|---|---|
| The pipe `Roda.Search.<user's SID>` | One JSON line each way (`SearchPipe.cs`, `SearchQuery.cs`). The helper that answers can be older than the Roda or the window that asks. So add fields, and never rename or remove them |
| `RodaFind.exe` | `--query <text>`, `--theme-file <Roda theme .xaml>`, `--kept <file>`, `--search <name>`, `--edit`, `--roda <Roda.exe>`, and the "Find duplicates" arguments below. `--kept` names the JSON file with the kept searches (`KeptSearches.cs`); without it the window has no "Keep this search" button. `--search` opens the window with a kept search, and `--edit` makes the button save it back. `--roda` names the program that "Turn on" runs with `/fast-search=on <this folder>`: exit code 0 when it is on, otherwise the reason on standard output, or nothing after a no. Roda reads, renames and removes the searches in the same file, so add fields, and never rename or remove them. Without `--theme-file` it reads the theme from Roda's `settings.json` itself (`FindTheme.cs`), as when Ianitor's panel starts it. Without Roda it keeps its own dark colours |
| `RodaSearchHost.exe` | `--install <user>` (as administrator), and `--after-update`. Exit code 3 of `--after-update` means that the protected copy is another version, and that `--install` from the newer release renews it |
| `part.json` | The channel these rules make up, and the oldest Roda that follows them. A change that breaks them needs a new channel number |

Roda's setup carries a starting copy of both programs, built from the git submodule `Spokes/Spoke-Aliquid`. So search
works on a new or offline PC. Roda's Spokes page puts a newer release in a folder of its own, and Roda runs the newer of
the two.

**The names on the PC stay Roda's:** `RodaSearchHost.exe`, `RodaFind.exe`, the task "Roda search", the pipe and its mutex.
A PC where Roda already set up the helper keeps working. Names of its own would need Roda's setup to move the task over.

## Find duplicates and czkawka

`RodaFind.exe --duplicates --czkawka <czkawka_cli.exe> --work <folder> [--drive X:\]` opens the "Find duplicates" window.

- Spoke-Aliquid starts czkawka's command-line program, `czkawka_cli` (MIT), as a separate program and reads its JSON
  (`Czkawka.cs`). This repository carries no czkawka code. Roda gets `czkawka_cli.exe` through its Spoke Manager and
  passes its path.
- The work folder holds czkawka's `<Finder>.json` and `folders.txt`, the folders the user chose.
- Spoke-Aliquid never gives czkawka its delete switch. It moves the ticked files itself (`RecycleBinMover.cs`), and it
  leaves a file on a drive that has no Recycle Bin.
- The move uses `FOF_WANTNUKEWARNING`: when Windows cannot recycle a file, for example because it is too large, Windows
  asks before it deletes the file permanently. Windows does not report the answer, so
  `RecycleBinContents.cs` reads the Recycle Bin after the move, and the window says how many files are not in it. If the
  bin cannot be read, the window counts the files as moved.
- `DuplicateFolders.cs` chooses the folders. With `--drive` it takes the user's own folders on that drive. In a whole
  drive it leaves out the root folders in `FileIndex.SystemRootFolders`.

## Build and test

```powershell
git submodule update --init   # Roda-Look, the box Roda and its Spokes share
dotnet build Spoke-Aliquid.slnx -p:Platform=x64
dotnet test  Spoke-Aliquid.slnx -p:Platform=x64
```

On Linux or macOS, add `-p:EnableWindowsTargeting=true` to compile. The tests need Windows to run.

### Make a release

GitHub makes the releases (`.github/workflows/release.yml`).

1. In a pull request, change the version in `Directory.Build.props`.
2. In the same pull request, write the release notes in `docs/release-notes/<version>.md`.
3. Merge the pull request when its check passes.

After the merge, GitHub runs the tests again on Windows, starts the packed programs, and publishes the release. If a step
fails, it publishes nothing. A version that already has a tag is not published again.

Each check keeps pictures of the windows for 7 days: open the check on GitHub and download `windows`.

`pack.ps1` makes the files in `release`:

| File | What it holds |
|---|---|
| `Spoke-Aliquid-<version>-win-x64.zip` | Both programs with their .NET runtime, `part.json`, the README and the licences |
| `Spoke-Aliquid-<version>-helper.zip` | The search helper alone, with only the parts of .NET it uses (trimmed). Roda puts it in the protected folder |
| `part.json`, `SHA256SUMS` | What Roda reads before it downloads a zip |

### The Windows PE build

`-p:AliquidPE=true` (or Roda's `-p:RodaPE=true`) defines `ALIQUID_PE`. In this build, `RodaFind`:

- runs the engine inside its window, because in Windows PE it runs as SYSTEM, which can read the volumes;
- can show deleted files;
- copies to the rescue stick;
- reads the stick's settings first.

The helper is not used there.

## Where the code came from

The search was written inside Roda from 3 December 2026 (`src/Roda.Search`, `src/Roda.Search.Host`, `src/Roda.Find` and
their tests). It moved here on 11 December 2026, with these changes:

- the namespaces: `Roda.Search` is now `Aliquid.Engine`, `Roda.Search.Host` is `Aliquid.Host`, and `Roda.Find` is
  `Aliquid.Find`;
- the switch of the PE build: `ALIQUID_PE` in place of Roda's `RODAPE`;
- `RodaFind` has its own copy of Roda's theme-name rules (`ThemeNames.cs`).

Comments in the code still give Roda's dates and card numbers. The decisions behind them, and the plans for the search,
are in Roda's [ROADMAP.md](https://github.com/Erlbon/Roda/blob/main/docs/ROADMAP.md).
