// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/DriveCatalog.cs); the dates and cards below are Roda's.
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Aliquid.Engine
{
    public enum DriveState { Waiting, Loading, Ready, Locked, Failed }

    /// <summary>A drive as shown in the drive list and in status lines.</summary>
    public sealed class DriveStatus
    {
        public char Letter { get; set; }
        public string Label { get; set; }
        public string Format { get; set; }
        public long TotalBytes { get; set; }
        public DriveState State { get; set; }
        /// <summary>"table" (raw $MFT) or "walk" (folder walk for non-NTFS, or when the table could not be read).</summary>
        public string Method { get; set; }
        public double Progress { get; set; }
        public int Entries { get; set; }
        public long MemoryBytes { get; set; }
        public double LoadMs { get; set; }
        public string Message { get; set; }
        /// <summary>True when the drive's change journal is followed (desktop).</summary>
        public bool Live { get; set; }

        public string Display
        {
            get
            {
                string size = TotalBytes > 0 ? " " + SizeText.Format(TotalBytes) : "";
                string label = string.IsNullOrWhiteSpace(Label) ? "" : " " + Label;
                return $"{Letter}:{label}{size} {Format}".Trim();
            }
        }
    }

    /// <summary>Which drives are searched (824A desktop: fixed internal drives; 831A PE: all internal drives).</summary>
    public static class DriveCatalog
    {
        /// <summary>True inside Windows PE (the MiniNT key exists only there).</summary>
        public static bool IsWinPE
        {
            get
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT");
                    return key != null;
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// Fixed drives, minus (in the PE) the PE's own system drive and any drive holding an \ianitorpe folder
        /// (the Ianitor stick). Locked or unreadable fixed drives are listed with state Locked.
        /// </summary>
        public static List<DriveStatus> InternalDrives()
        {
            bool pe = IsWinPE;
            string peRoot = pe ? Path.GetPathRoot(Environment.SystemDirectory) : null;
            var list = new List<DriveStatus>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed) continue;
                    char letter = char.ToUpperInvariant(d.Name[0]);
                    if (pe && string.Equals(d.Name, peRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    var s = new DriveStatus { Letter = letter, State = DriveState.Waiting };
                    if (!d.IsReady)
                    {
                        s.State = DriveState.Locked;
                        s.Message = "Locked (BitLocker) or not readable";
                        list.Add(s);
                        continue;
                    }
                    if (pe && Directory.Exists(Path.Combine(d.Name, "ianitorpe"))) continue;
                    s.Label = d.VolumeLabel;
                    s.Format = d.DriveFormat;
                    s.TotalBytes = d.TotalSize;
                    list.Add(s);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list.OrderBy(s => s.Letter).ToList();
        }

        /// <summary>Removable drives and drives holding \ianitorpe: the targets for "Copy to stick" (830A).</summary>
        public static List<DriveStatus> CopyTargets()
        {
            var list = new List<DriveStatus>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    bool stick = d.DriveType == DriveType.Removable || Directory.Exists(Path.Combine(d.Name, "ianitorpe"));
                    if (!stick) continue;
                    list.Add(new DriveStatus
                    {
                        Letter = char.ToUpperInvariant(d.Name[0]),
                        Label = d.VolumeLabel,
                        Format = d.DriveFormat,
                        TotalBytes = d.AvailableFreeSpace, // shown as "free" by the window
                        State = DriveState.Ready
                    });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list;
        }
    }

    public static class SizeText
    {
        public static string Format(long bytes)
        {
            if (bytes < 0) return "";
            if (bytes < 1024) return bytes + " B";
            double v = bytes;
            string[] units = { "KB", "MB", "GB", "TB" };
            int u = -1;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            return (v >= 100 ? v.ToString("0") : v.ToString("0.#")) + " " + units[u];
        }
    }
}
