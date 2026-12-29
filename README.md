# Spoke-Aliquid

Spoke-Aliquid is the file search for [Roda](https://github.com/Erlbon/Roda). It finds files and folders by name as you
type. It also finds duplicate files, empty folders and broken files.

It is fast because it reads the NTFS file table of your drives directly. The file table is the list of all files on a
drive. After that, it follows the changes on the drive.

*Aliquid* is Latin for "something". Until 23 December 2026 the name was Spoke-Indago.

## The two windows

| Window | What you do there |
|---|---|
| **Find files** | Search for a file or folder. Then open it, open its folder, or copy the files you found |
| **Find duplicates** | Search for duplicate files, empty folders and broken files. Then move the ones you tick to the Recycle Bin |

You open both windows from the Roda menu.

## Keep a search

Press **Keep this search** in **Find files** and give the search a name. It becomes a line in Roda's Files menu. A click
on the line opens the window and searches again, so "Last 7 days" always means the last seven days. To change, rename or
remove a kept search, right-click its line.

## Turn fast file search on or off

Fast file search uses a small helper program. The helper starts each time you sign in to Windows. It keeps the list of
files in memory, and it has no window.

To turn it on:

1. Open **Find files** from the Roda menu.
2. Press **Turn on**.
3. Allow administrator rights when Windows asks. Roda then downloads the helper from GitHub, so the PC must be online.

To turn it off, press **Turn off fast file search** in the same window. This also removes the helper's protected copy.
Roda's search box then finds programs only.

## Find duplicates

> [!WARNING]
> Check the list before you press **Move to the Recycle Bin**. In each group of duplicates, every copy except the oldest
> is already ticked, and the files move without another question.

- If you tick every copy in a group, the oldest copy stays.
- If a drive has no Recycle Bin, its files stay where they are. The note in the list gives the reason.
- If a file is too large for the Recycle Bin, Windows asks if you want to delete it permanently. If you answer yes, you
  cannot get the file back from the Recycle Bin. The window then says how many files Windows deleted permanently.

The window searches your own folders: Documents, Pictures, Downloads, Desktop, Music and Videos. Press **Change...** to
add or remove folders and drives.

When you add a whole drive, the search leaves out the folders of Windows and of installed programs, such as `Windows`,
`Program Files` and `ProgramData`. It does not leave out other program folders, such as `D:\Games`.

The search itself is done by [czkawka](https://github.com/qarmin/czkawka), a separate program (MIT licence). Roda
downloads it when you need it.

## What it changes on your PC

Searching does not change your files. Spoke-Aliquid writes or moves only these things:

- the copies you ask for, with a list in `copy-log.txt` beside them;
- the files and folders you tick in **Find duplicates**, which go to the Recycle Bin;
- a work folder for **Find duplicates**, with the folders you chose and the last results;
- the protected copy of the helper in `%ProgramFiles%\Roda\SearchHost`, and the scheduled task "Roda search", when you
  turn fast file search on.

## For developers

How it works, how Roda uses it, and how to build and release it are in
[docs/DEVELOPING.md](https://github.com/Erlbon/Spoke-Aliquid/blob/main/docs/DEVELOPING.md).

## Licence

Apache License 2.0 (see `LICENSE`). The Jost typeface is by others, under the SIL Open Font License 1.1 (see
`THIRD-PARTY-NOTICES.md`).
