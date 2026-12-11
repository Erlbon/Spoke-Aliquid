// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/Ntfs/MftRecord.cs); the dates and cards below are Roda's.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Indago.Engine.Ntfs
{
    /// <summary>The facts the search keeps from one file record. File contents are never read.</summary>
    public sealed class MftRecord
    {
        public long RecordNumber;
        public bool InUse;
        public bool IsDirectory;
        /// <summary>Record number of the base record when this is an extension record; 0 for a base record.</summary>
        public long BaseRecord;
        public string Name;
        public long ParentRecord = -1;
        /// <summary>0 POSIX, 1 Win32, 2 DOS (8.3), 3 Win32 and DOS; 255 = no name seen.</summary>
        public byte NameSpace = 255;
        /// <summary>Size of the unnamed data stream; -1 when this record holds none.</summary>
        public long Size = -1;
        /// <summary>Size as written in the file name attribute (often stale); fallback only.</summary>
        public long FileNameSize = -1;
        /// <summary>Last write time (FILETIME, UTC) from $STANDARD_INFORMATION; 0 when not in this record.</summary>
        public long Modified;
        /// <summary>Last write time from $FILE_NAME; fallback only.</summary>
        public long FileNameModified;
        /// <summary>True when the record has an $ATTRIBUTE_LIST (some attributes live in extension records).</summary>
        public bool HasAttributeList;

        public void Reset(long recordNumber)
        {
            RecordNumber = recordNumber;
            InUse = false;
            IsDirectory = false;
            BaseRecord = 0;
            Name = null;
            ParentRecord = -1;
            NameSpace = 255;
            Size = -1;
            FileNameSize = -1;
            Modified = 0;
            FileNameModified = 0;
            HasAttributeList = false;
        }
    }

    /// <summary>One run of a non-resident attribute: <see cref="Lcn"/> -1 means sparse (no clusters).</summary>
    public readonly struct DataRun
    {
        public DataRun(long lcn, long length) { Lcn = lcn; Length = length; }
        public long Lcn { get; }
        public long Length { get; }
    }

    /// <summary>The facts of the NTFS boot sector the reader needs.</summary>
    public sealed class NtfsBootSector
    {
        public int BytesPerSector;
        public int ClusterSize;
        public long MftLcn;
        public int RecordSize;
        public long TotalSectors;

        /// <summary>Returns null when the sector is not an NTFS boot sector.</summary>
        public static NtfsBootSector Parse(ReadOnlySpan<byte> s)
        {
            if (s.Length < 512 || Encoding.ASCII.GetString(s.Slice(3, 8)) != "NTFS    ") return null;
            int bps = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(0x0B));
            int spcRaw = s[0x0D];
            int spc = spcRaw <= 0x80 ? spcRaw : 1 << (256 - spcRaw);
            if (bps < 256 || (bps & (bps - 1)) != 0 || spc == 0) return null;
            int cluster = bps * spc;
            sbyte cpr = unchecked((sbyte)s[0x40]);
            int recordSize = cpr > 0 ? cpr * cluster : 1 << -cpr;
            if (recordSize < 256 || recordSize > 65536) return null;
            return new NtfsBootSector
            {
                BytesPerSector = bps,
                ClusterSize = cluster,
                MftLcn = BinaryPrimitives.ReadInt64LittleEndian(s.Slice(0x30)),
                RecordSize = recordSize,
                TotalSectors = BinaryPrimitives.ReadInt64LittleEndian(s.Slice(0x28))
            };
        }
    }

    /// <summary>Parses raw FILE records. Pure functions over bytes, so the tests can feed them made-up records.</summary>
    public static class MftRecordParser
    {
        public const uint TypeStandardInformation = 0x10;
        public const uint TypeAttributeList = 0x20;
        public const uint TypeFileName = 0x30;
        public const uint TypeData = 0x80;
        public const uint TypeEnd = 0xFFFFFFFF;

        private const uint FileMagic = 0x454C4946; // "FILE"

        /// <summary>Puts back the last two bytes of every sector (the update sequence). False = torn or not a record.</summary>
        public static bool ApplyFixup(Span<byte> rec, int bytesPerSector)
        {
            if (rec.Length < 48 || BinaryPrimitives.ReadUInt32LittleEndian(rec) != FileMagic) return false;
            int usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(4));
            int usaCount = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(6));
            if (usaCount == 0 || usaOffset + usaCount * 2 > rec.Length) return false;
            ushort usn = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(usaOffset));
            for (int i = 1; i < usaCount; i++)
            {
                int pos = i * bytesPerSector - 2;
                if (pos + 2 > rec.Length) break;
                if (BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(pos)) != usn) return false;
                rec[pos] = rec[usaOffset + i * 2];
                rec[pos + 1] = rec[usaOffset + i * 2 + 1];
            }
            return true;
        }

        /// <summary>
        /// Reads the facts of one record whose fixup is already applied. Returns false when it is not a FILE record.
        /// </summary>
        public static bool Parse(ReadOnlySpan<byte> rec, long recordNumber, MftRecord into)
        {
            into.Reset(recordNumber);
            if (rec.Length < 48 || BinaryPrimitives.ReadUInt32LittleEndian(rec) != FileMagic) return false;

            ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(0x16));
            into.InUse = (flags & 0x1) != 0;
            into.IsDirectory = (flags & 0x2) != 0;
            into.BaseRecord = (long)(BinaryPrimitives.ReadUInt64LittleEndian(rec.Slice(0x20)) & 0xFFFFFFFFFFFF);

            int bytesInUse = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(0x18)), (uint)rec.Length);
            int off = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(0x14));

            while (off + 16 <= bytesInUse)
            {
                uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off));
                if (type == TypeEnd) break;
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off + 4));
                if (len < 16 || off + len > bytesInUse) break;
                var attr = rec.Slice(off, len);
                bool nonResident = attr[8] != 0;
                int nameLength = attr[9];

                if (type == TypeAttributeList)
                {
                    into.HasAttributeList = true;
                }
                else if (!nonResident && (type == TypeStandardInformation || type == TypeFileName))
                {
                    if (TryResidentValue(attr, out var value))
                    {
                        if (type == TypeStandardInformation && value.Length >= 0x10)
                        {
                            into.Modified = BinaryPrimitives.ReadInt64LittleEndian(value.Slice(0x08));
                        }
                        else if (type == TypeFileName && value.Length >= 0x42)
                        {
                            ReadFileName(value, into);
                        }
                    }
                }
                else if (type == TypeData && nameLength == 0)
                {
                    if (nonResident)
                    {
                        if (attr.Length >= 0x38 && BinaryPrimitives.ReadInt64LittleEndian(attr.Slice(0x10)) == 0)
                        {
                            into.Size = BinaryPrimitives.ReadInt64LittleEndian(attr.Slice(0x30));
                        }
                    }
                    else if (attr.Length >= 0x18)
                    {
                        into.Size = BinaryPrimitives.ReadUInt32LittleEndian(attr.Slice(0x10));
                    }
                }

                off += len;
            }
            return true;
        }

        private static bool TryResidentValue(ReadOnlySpan<byte> attr, out ReadOnlySpan<byte> value)
        {
            value = default;
            if (attr.Length < 0x18) return false;
            int valueLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(attr.Slice(0x10));
            int valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr.Slice(0x14));
            if (valueLength < 0 || valueOffset + valueLength > attr.Length) return false;
            value = attr.Slice(valueOffset, valueLength);
            return true;
        }

        private static void ReadFileName(ReadOnlySpan<byte> v, MftRecord into)
        {
            int nameChars = v[0x40];
            byte ns = v[0x41];
            if (0x42 + nameChars * 2 > v.Length) return;
            // Keep the first long name; a DOS 8.3 name only when nothing better has been seen.
            bool better = into.NameSpace == 255 || (into.NameSpace == 2 && ns != 2);
            if (!better) return;
            into.NameSpace = ns;
            into.ParentRecord = (long)(BinaryPrimitives.ReadUInt64LittleEndian(v) & 0xFFFFFFFFFFFF);
            into.FileNameModified = BinaryPrimitives.ReadInt64LittleEndian(v.Slice(0x10));
            into.FileNameSize = BinaryPrimitives.ReadInt64LittleEndian(v.Slice(0x30));
            into.Name = Encoding.Unicode.GetString(v.Slice(0x42, nameChars * 2));
        }

        /// <summary>The unnamed $DATA runs in one record, as (lowest VCN, runs) pieces.</summary>
        public static List<(long LowestVcn, List<DataRun> Runs, long RealSize)> ReadDataRuns(ReadOnlySpan<byte> rec)
        {
            var result = new List<(long, List<DataRun>, long)>();
            int bytesInUse = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(0x18)), (uint)rec.Length);
            int off = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(0x14));
            while (off + 16 <= bytesInUse)
            {
                uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off));
                if (type == TypeEnd) break;
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off + 4));
                if (len < 16 || off + len > bytesInUse) break;
                var attr = rec.Slice(off, len);
                if (type == TypeData && attr[9] == 0 && attr[8] != 0 && attr.Length >= 0x40)
                {
                    long lowest = BinaryPrimitives.ReadInt64LittleEndian(attr.Slice(0x10));
                    int runsOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr.Slice(0x20));
                    long realSize = lowest == 0 ? BinaryPrimitives.ReadInt64LittleEndian(attr.Slice(0x30)) : -1;
                    if (runsOffset < len) result.Add((lowest, DecodeRuns(attr.Slice(runsOffset)), realSize));
                }
                off += len;
            }
            return result;
        }

        /// <summary>Record numbers named by $DATA entries of a resident $ATTRIBUTE_LIST (extents of a big $MFT).</summary>
        public static List<long> AttributeListDataRecords(ReadOnlySpan<byte> rec, long self)
        {
            var result = new List<long>();
            int bytesInUse = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(0x18)), (uint)rec.Length);
            int off = BinaryPrimitives.ReadUInt16LittleEndian(rec.Slice(0x14));
            while (off + 16 <= bytesInUse)
            {
                uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off));
                if (type == TypeEnd) break;
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(off + 4));
                if (len < 16 || off + len > bytesInUse) break;
                var attr = rec.Slice(off, len);
                if (type == TypeAttributeList && attr[8] == 0 && TryResidentValue(attr, out var list))
                {
                    int e = 0;
                    while (e + 0x1A <= list.Length)
                    {
                        uint etype = BinaryPrimitives.ReadUInt32LittleEndian(list.Slice(e));
                        int elen = BinaryPrimitives.ReadUInt16LittleEndian(list.Slice(e + 4));
                        if (elen < 0x1A) break;
                        long recNo = (long)(BinaryPrimitives.ReadUInt64LittleEndian(list.Slice(e + 0x10)) & 0xFFFFFFFFFFFF);
                        if (etype == TypeData && list[e + 6] == 0 && recNo != self && !result.Contains(recNo)) result.Add(recNo);
                        e += elen;
                    }
                }
                off += len;
            }
            return result;
        }

        public static List<DataRun> DecodeRuns(ReadOnlySpan<byte> runs)
        {
            var list = new List<DataRun>();
            long lcn = 0;
            int p = 0;
            while (p < runs.Length)
            {
                byte header = runs[p];
                if (header == 0) break;
                int lenSize = header & 0x0F;
                int offSize = header >> 4;
                if (lenSize == 0 || lenSize > 8 || offSize > 8 || p + 1 + lenSize + offSize > runs.Length) break;
                long length = 0;
                for (int i = 0; i < lenSize; i++) length |= (long)runs[p + 1 + i] << (8 * i);
                if (offSize == 0)
                {
                    list.Add(new DataRun(-1, length));
                }
                else
                {
                    long delta = 0;
                    for (int i = 0; i < offSize; i++) delta |= (long)runs[p + 1 + lenSize + i] << (8 * i);
                    if ((runs[p + lenSize + offSize] & 0x80) != 0 && offSize < 8) delta |= -1L << (8 * offSize); // sign
                    lcn += delta;
                    list.Add(new DataRun(lcn, length));
                }
                p += 1 + lenSize + offSize;
            }
            return list;
        }
    }
}
