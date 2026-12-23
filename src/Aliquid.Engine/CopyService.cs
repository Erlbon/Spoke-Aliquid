// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/CopyService.cs); the dates and cards below are Roda's.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Aliquid.Engine
{
    /// <summary>One file to copy: where it is, and its path below the copy folder.</summary>
    public sealed class CopyItem
    {
        public string Source { get; set; }
        public string Relative { get; set; }
        public long Size { get; set; }
    }

    public sealed class CopyPlan
    {
        public List<CopyItem> Items { get; } = new List<CopyItem>();
        /// <summary>Folders found below chosen folders that could not be opened (listed in the log).</summary>
        public List<string> Unlistable { get; } = new List<string>();
        /// <summary>Junctions and symbolic links to folders below chosen folders: not followed, listed in the log.</summary>
        public List<string> Skipped { get; } = new List<string>();
        public long TotalBytes => Items.Sum(i => i.Size);
    }

    public sealed class CopyReport
    {
        public string Folder { get; set; }
        public int Copied { get; set; }
        public long CopiedBytes { get; set; }
        public List<(string Path, string Reason)> Failed { get; } = new List<(string, string)>();
        public bool Cancelled { get; set; }
        public string LogPath { get; set; }
    }

    /// <summary>
    /// "Copy to stick" (830A, 832A): a new folder <c>Found files\yyyy-MM-dd HH.mm</c> at the stick's root, each file
    /// below it under its drive letter and folder path; folders are copied with everything below them; unreadable
    /// files are skipped and listed in copy-log.txt; dates are kept. The desktop "Copy to..." uses the flat layout.
    /// </summary>
    public static class CopyService
    {
        public const string FoundFolderName = "Found files";

        /// <param name="keepPath">True: C:\Users\Ola\x.doc goes to C\Users\Ola\x.doc. False: to x.doc (folders keep their tree).</param>
        public static CopyPlan Plan(IEnumerable<SearchHit> hits, bool keepPath, CancellationToken cancel = default)
        {
            var plan = new CopyPlan();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedFlat = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hit in hits)
            {
                if (hit.IsDeleted) continue; // deleted records cannot be copied from here (829B)
                string source = hit.FullPath;
                string top = keepPath ? KeepPathRelative(source) : UniqueFlat(hit.Name, usedFlat);
                if (!hit.IsDirectory)
                {
                    if (seen.Add(source)) plan.Items.Add(new CopyItem { Source = source, Relative = top, Size = hit.Size });
                    continue;
                }
                var stack = new Stack<(string Dir, string Rel)>();
                stack.Push((source, top));
                var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false };
                while (stack.Count > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    var (dir, rel) = stack.Pop();
                    try
                    {
                        foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options))
                        {
                            string childRel = Path.Combine(rel, info.Name);
                            if ((info.Attributes & FileAttributes.Directory) != 0)
                            {
                                if ((info.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push((info.FullName, childRel));
                                else plan.Skipped.Add(info.FullName);
                            }
                            else if (seen.Add(info.FullName))
                            {
                                plan.Items.Add(new CopyItem { Source = info.FullName, Relative = childRel, Size = ((FileInfo)info).Length });
                            }
                        }
                    }
                    catch (IOException) { plan.Unlistable.Add(dir); }
                    catch (UnauthorizedAccessException) { plan.Unlistable.Add(dir); }
                }
            }
            return plan;
        }

        /// <summary>"C:\Users\Ola\x.doc" to "C\Users\Ola\x.doc".</summary>
        public static string KeepPathRelative(string fullPath)
        {
            if (fullPath.Length >= 2 && fullPath[1] == ':')
                return fullPath[0] + fullPath.Substring(2);
            return fullPath.TrimStart('\\');
        }

        private static string UniqueFlat(string name, HashSet<string> used)
        {
            string candidate = name;
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int n = 2; !used.Add(candidate); n++) candidate = $"{stem} ({n}){ext}";
            return candidate;
        }

        /// <summary>A new, not yet existing folder "Found files\2026-12-03 14.12" (or " (2)") under <paramref name="stickRoot"/>.</summary>
        public static string NewRunFolder(string stickRoot, DateTime now)
        {
            string baseName = Path.Combine(stickRoot, FoundFolderName, now.ToString("yyyy-MM-dd HH.mm"));
            string folder = baseName;
            for (int n = 2; Directory.Exists(folder) || File.Exists(folder); n++) folder = $"{baseName} ({n})";
            return folder;
        }

        /// <summary>Copies the plan into <paramref name="folder"/>. <paramref name="progress"/> gets (bytes done, current file).</summary>
        public static CopyReport Copy(CopyPlan plan, string folder, Action<long, string> progress = null, CancellationToken cancel = default)
        {
            var report = new CopyReport { Folder = folder };
            Directory.CreateDirectory(folder);
            var buffer = new byte[1 << 20];
            long done = 0;
            foreach (var item in plan.Items)
            {
                if (cancel.IsCancellationRequested) { report.Cancelled = true; break; }
                string target = Path.Combine(folder, item.Relative);
                progress?.Invoke(done, item.Source);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target)) target = UniqueOnDisk(target);
                    var info = new FileInfo(item.Source);
                    using (var src = new FileStream(item.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                    using (var dst = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
                    {
                        int n;
                        while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (cancel.IsCancellationRequested) break;
                            dst.Write(buffer, 0, n);
                            done += n;
                            progress?.Invoke(done, item.Source);
                        }
                    }
                    if (cancel.IsCancellationRequested)
                    {
                        TryDelete(target);
                        report.Cancelled = true;
                        break;
                    }
                    try
                    {
                        File.SetCreationTimeUtc(target, info.CreationTimeUtc);
                        File.SetLastWriteTimeUtc(target, info.LastWriteTimeUtc);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    report.Copied++;
                    report.CopiedBytes += item.Size;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    TryDelete(target);
                    report.Failed.Add((item.Source, ex.Message));
                }
            }
            foreach (var dir in plan.Unlistable) report.Failed.Add((dir, "Folder could not be opened"));
            foreach (var dir in plan.Skipped) report.Failed.Add((dir, "A link to another folder: not followed"));
            report.LogPath = WriteLog(report, plan);
            return report;
        }

        private static string UniqueOnDisk(string path)
        {
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            string candidate = path;
            for (int n = 2; File.Exists(candidate); n++) candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            return candidate;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static string WriteLog(CopyReport report, CopyPlan plan)
        {
            string path = Path.Combine(report.Folder, "copy-log.txt");
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("Roda Find files - copy log " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine($"Copied {report.Copied} of {plan.Items.Count} files ({SizeText.Format(report.CopiedBytes)}).");
                if (report.Cancelled) sb.AppendLine("Stopped by the user before the end.");
                if (report.Failed.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Not copied:");
                    foreach (var (p, reason) in report.Failed) sb.AppendLine("  " + p + "  -  " + reason);
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                return path;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
