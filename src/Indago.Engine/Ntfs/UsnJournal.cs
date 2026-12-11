// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/Ntfs/UsnJournal.cs); the dates and cards below are Roda's.
using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Indago.Engine.Ntfs
{
    /// <summary>
    /// Follows a volume's NTFS change journal (USN) and applies each change to a <see cref="FileIndex"/> (desktop build).
    /// Only reads the journal: it never creates, resizes or deletes one. A volume without an active journal is simply
    /// not kept current.
    /// </summary>
    public sealed class UsnJournal : IDisposable
    {
        private const uint ReasonFileDelete = 0x00000200;
        private const uint AttributeDirectory = 0x10;

        private readonly SafeFileHandle _volume;
        private readonly FileIndex _index;
        private readonly int _recordSize;
        private readonly ulong _journalId;
        private long _nextUsn;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private Thread _thread;

        /// <summary>Raised (on the journal thread) when the journal was reset or wrapped past us: reload the drive.</summary>
        public event Action<UsnJournal> Lost;

        private readonly int _bytesPerSector;

        private UsnJournal(SafeFileHandle volume, FileIndex index, int recordSize, int bytesPerSector, ulong journalId, long nextUsn)
        {
            _bytesPerSector = bytesPerSector;
            _volume = volume;
            _index = index;
            _recordSize = recordSize;
            _journalId = journalId;
            _nextUsn = nextUsn;
        }

        /// <summary>
        /// Asks the volume for its journal. Call BEFORE reading the table, so no change made during the read is missed.
        /// Returns false when the volume has no active journal.
        /// </summary>
        public static unsafe bool TryQuery(SafeFileHandle volume, out ulong journalId, out long nextUsn)
        {
            journalId = 0;
            nextUsn = 0;
            var data = new byte[80];
            fixed (byte* p = data)
            {
                if (!NativeMethods.DeviceIoControl(volume, NativeMethods.FSCTL_QUERY_USN_JOURNAL, null, 0, p, data.Length,
                        out int returned, IntPtr.Zero) || returned < 24)
                    return false;
            }
            journalId = BinaryPrimitives.ReadUInt64LittleEndian(data);
            nextUsn = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(16));
            return true;
        }

        public static UsnJournal Follow(SafeFileHandle volume, FileIndex index, NtfsBootSector boot, ulong journalId, long fromUsn)
        {
            var j = new UsnJournal(volume, index, boot.RecordSize, boot.BytesPerSector, journalId, fromUsn);
            j._thread = new Thread(j.Loop) { IsBackground = true, Name = "Roda search journal " + index.Drive, Priority = ThreadPriority.BelowNormal };
            j._thread.Start();
            return j;
        }

        private void Loop()
        {
            var output = new byte[64 * 1024];
            var input = new byte[40];
            while (!_stop.IsCancellationRequested)
            {
                // READ_USN_JOURNAL_DATA_V0: StartUsn, ReasonMask, ReturnOnlyOnClose, Timeout, BytesToWaitFor, UsnJournalID
                BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(0), _nextUsn);
                BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(8), 0xFFFFFFFF);
                BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(12), 1);
                BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(16), 0);
                BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(24), 0);
                BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32), _journalId);

                int returned;
                int error = 0;
                unsafe
                {
                    fixed (byte* pin = input)
                    fixed (byte* pout = output)
                    {
                        if (!NativeMethods.DeviceIoControl(_volume, NativeMethods.FSCTL_READ_USN_JOURNAL, pin, input.Length,
                                pout, output.Length, out returned, IntPtr.Zero))
                            error = Marshal.GetLastWin32Error();
                    }
                }
                if (error != 0)
                {
                    if (_stop.IsCancellationRequested) return;
                    if (error == NativeMethods.ERROR_JOURNAL_ENTRY_DELETED || error == NativeMethods.ERROR_JOURNAL_NOT_ACTIVE ||
                        error == NativeMethods.ERROR_JOURNAL_DELETE_IN_PROGRESS)
                    {
                        Lost?.Invoke(this);
                        return;
                    }
                    _stop.Token.WaitHandle.WaitOne(5000);
                    continue;
                }

                long next = BinaryPrimitives.ReadInt64LittleEndian(output);
                int applied = Apply(output.AsSpan(8, Math.Max(0, returned - 8)));
                bool moved = next != _nextUsn;
                _nextUsn = next;
                if (applied == 0 && !moved) _stop.Token.WaitHandle.WaitOne(1000);
                else if (applied == 0) _stop.Token.WaitHandle.WaitOne(250);
            }
        }

        private int Apply(ReadOnlySpan<byte> records)
        {
            int count = 0;
            int p = 0;
            while (p + 60 <= records.Length)
            {
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(records.Slice(p));
                if (len < 60 || p + len > records.Length) break;
                var r = records.Slice(p, len);
                ushort major = BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(4));
                if (major == 2)
                {
                    long frn = (long)(BinaryPrimitives.ReadUInt64LittleEndian(r.Slice(8)) & 0xFFFFFFFFFFFF);
                    long parent = (long)(BinaryPrimitives.ReadUInt64LittleEndian(r.Slice(16)) & 0xFFFFFFFFFFFF);
                    long stamp = BinaryPrimitives.ReadInt64LittleEndian(r.Slice(32));
                    uint reason = BinaryPrimitives.ReadUInt32LittleEndian(r.Slice(40));
                    uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(r.Slice(52));
                    int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(56));
                    int nameOff = BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(58));
                    if (nameOff + nameLen <= len)
                    {
                        string name = Encoding.Unicode.GetString(r.Slice(nameOff, nameLen));
                        if ((reason & ReasonFileDelete) != 0)
                        {
                            _index.Remove(frn);
                        }
                        else
                        {
                            bool dir = (attributes & AttributeDirectory) != 0;
                            long size = -1, modified = stamp;
                            var rec = ReadRecord(frn);
                            if (rec != null)
                            {
                                if (rec.Size >= 0) size = rec.Size;
                                if (rec.Modified != 0) modified = rec.Modified;
                            }
                            _index.Upsert(frn, parent, name, dir, size, modified);
                        }
                        count++;
                    }
                }
                p += len;
            }
            return count;
        }

        /// <summary>The file's current record via FSCTL_GET_NTFS_FILE_RECORD (size and last write time). Null on failure.</summary>
        private unsafe MftRecord ReadRecord(long frn)
        {
            var input = new byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(input, frn);
            var output = new byte[12 + _recordSize];
            int returned;
            fixed (byte* pin = input)
            fixed (byte* pout = output)
            {
                if (!NativeMethods.DeviceIoControl(_volume, NativeMethods.FSCTL_GET_NTFS_FILE_RECORD, pin, 8, pout,
                        output.Length, out returned, IntPtr.Zero))
                    return null;
            }
            // The call answers with the nearest lower record in use when this one is free: check it is ours.
            long got = (long)(BinaryPrimitives.ReadUInt64LittleEndian(output) & 0xFFFFFFFFFFFF);
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(8));
            if (got != frn || length <= 0 || 12 + length > returned) return null;
            var buffer = output.AsSpan(12, length).ToArray();
            var copy = (byte[])buffer.Clone();
            // The record normally comes with its fixups already applied; apply them only when they are still there.
            var use = MftRecordParser.ApplyFixup(copy, _bytesPerSector) ? copy : buffer;
            var rec = new MftRecord();
            return MftRecordParser.Parse(use, frn, rec) && rec.BaseRecord == 0 ? rec : null;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _thread?.Join(3000);
        }
    }
}
