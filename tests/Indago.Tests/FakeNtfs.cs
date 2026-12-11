// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search.Tests/FakeNtfs.cs); the dates and cards below are Roda's.
using Indago.Engine;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Indago.Tests
{
    /// <summary>
    /// Builds a tiny NTFS volume image in memory: a boot sector and a $MFT of 64 records of 1 KB, split over two
    /// fragments (records 0-31 at cluster 4, records 32-63 at cluster 20), with update-sequence fixups like a real disk.
    /// </summary>
    internal sealed class FakeNtfs
    {
        public const int Sector = 512;
        public const int Cluster = 4096;
        public const int RecordSize = 1024;
        public const int Records = 64;
        private const ushort Usn = 0x0007;

        private readonly byte[] _image = new byte[32 * Cluster];
        private readonly Dictionary<int, byte[]> _records = new Dictionary<int, byte[]>();

        public static long Time(int y, int m, int d) => new DateTime(y, m, d, 12, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();

        public FakeNtfs()
        {
            // Boot sector.
            Encoding.ASCII.GetBytes("NTFS    ").CopyTo(_image, 3);
            BinaryPrimitives.WriteUInt16LittleEndian(_image.AsSpan(0x0B), Sector);
            _image[0x0D] = Cluster / Sector;
            BinaryPrimitives.WriteInt64LittleEndian(_image.AsSpan(0x28), _image.Length / Sector);
            BinaryPrimitives.WriteInt64LittleEndian(_image.AsSpan(0x30), 4);
            _image[0x40] = unchecked((byte)(sbyte)-10); // 2^10 = 1024-byte records

            // Record 0: $MFT with its two fragments.
            var mftRuns = new byte[] { 0x11, 0x08, 0x04, 0x11, 0x08, 0x10, 0x00 };
            Add(0, R(inUse: true, dir: false).Si(Time(2020, 1, 1)).Fn(5, "$MFT", 3).DataNonResident(mftRuns, Records * RecordSize));
        }

        public FakeNtfs Add(int number, RecordBuilder rec)
        {
            _records[number] = rec.Build(number);
            return this;
        }

        /// <summary>Breaks a record's update sequence, like a write torn by a power cut.</summary>
        public FakeNtfs Tear(int number)
        {
            _records[number][Sector - 1] ^= 0xFF;
            return this;
        }

        public byte[] Image()
        {
            foreach (var kv in _records)
            {
                int n = kv.Key;
                long offset = n < 32 ? 4L * Cluster + n * RecordSize : 20L * Cluster + (n - 32) * RecordSize;
                kv.Value.CopyTo(_image, offset);
            }
            return _image;
        }

        public static RecordBuilder R(bool inUse, bool dir, long baseRecord = 0) => new RecordBuilder(inUse, dir, baseRecord);

        internal sealed class RecordBuilder
        {
            private readonly List<byte[]> _attrs = new List<byte[]>();
            private readonly bool _inUse, _dir;
            private readonly long _base;

            public RecordBuilder(bool inUse, bool dir, long baseRecord) { _inUse = inUse; _dir = dir; _base = baseRecord; }

            public RecordBuilder Si(long modified)
            {
                var v = new byte[0x48];
                BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(0x00), modified);
                BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(0x08), modified);
                _attrs.Add(Resident(0x10, v));
                return this;
            }

            public RecordBuilder Fn(long parent, string name, byte ns, long size = 0)
            {
                var nameBytes = Encoding.Unicode.GetBytes(name);
                var v = new byte[0x42 + nameBytes.Length];
                BinaryPrimitives.WriteUInt64LittleEndian(v, (ulong)parent | (1UL << 48)); // sequence number in the top bits
                BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(0x10), Time(2001, 1, 1)); // stale on purpose
                BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(0x30), size);
                v[0x40] = (byte)name.Length;
                v[0x41] = ns;
                nameBytes.CopyTo(v, 0x42);
                _attrs.Add(Resident(0x30, v));
                return this;
            }

            public RecordBuilder DataResident(int length)
            {
                _attrs.Add(Resident(0x80, new byte[length]));
                return this;
            }

            public RecordBuilder DataNonResident(byte[] runs, long realSize, long lowestVcn = 0)
            {
                int len = Align8(0x40 + runs.Length);
                var a = new byte[len];
                BinaryPrimitives.WriteUInt32LittleEndian(a, 0x80);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4), (uint)len);
                a[8] = 1;
                BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0A), 0x40);
                BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x10), lowestVcn);
                BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x20), 0x40);
                BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x28), realSize);
                BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x30), realSize);
                BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x38), realSize);
                runs.CopyTo(a, 0x40);
                _attrs.Add(a);
                return this;
            }

            /// <summary>A named stream (an alternate data stream): must not count as the file's size.</summary>
            public RecordBuilder NamedData(string name, int length)
            {
                var nameBytes = Encoding.Unicode.GetBytes(name);
                int valueOffset = Align8(0x18 + nameBytes.Length);
                int len = Align8(valueOffset + length);
                var a = new byte[len];
                BinaryPrimitives.WriteUInt32LittleEndian(a, 0x80);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4), (uint)len);
                a[9] = (byte)name.Length;
                BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0A), 0x18);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(0x10), (uint)length);
                BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x14), (ushort)valueOffset);
                nameBytes.CopyTo(a, 0x18);
                _attrs.Add(a);
                return this;
            }

            public RecordBuilder AttributeList() { _attrs.Add(Resident(0x20, new byte[0])); return this; }

            private static byte[] Resident(uint type, byte[] value)
            {
                int len = Align8(0x18 + value.Length);
                var a = new byte[len];
                BinaryPrimitives.WriteUInt32LittleEndian(a, type);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4), (uint)len);
                BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(0x10), (uint)value.Length);
                BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x14), 0x18);
                value.CopyTo(a, 0x18);
                return a;
            }

            private static int Align8(int n) => (n + 7) & ~7;

            public byte[] Build(int number)
            {
                var rec = new byte[RecordSize];
                Encoding.ASCII.GetBytes("FILE").CopyTo(rec, 0);
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(4), 0x30);                // update sequence offset
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(6), 1 + RecordSize / Sector); // its count
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(0x10), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(0x14), 0x38);
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(0x16), (ushort)((_inUse ? 1 : 0) | (_dir ? 2 : 0)));
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(0x1C), RecordSize);
                BinaryPrimitives.WriteUInt64LittleEndian(rec.AsSpan(0x20), (ulong)_base);
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(0x2C), (uint)number);
                int off = 0x38;
                foreach (var a in _attrs) { a.CopyTo(rec, off); off += a.Length; }
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(off), 0xFFFFFFFF);
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(0x18), (uint)(off + 8));

                // Fixup: save the last two bytes of each sector in the array, put the sequence number there instead.
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(0x30), Usn);
                for (int i = 1; i <= RecordSize / Sector; i++)
                {
                    int pos = i * Sector - 2;
                    rec[0x30 + i * 2] = rec[pos];
                    rec[0x30 + i * 2 + 1] = rec[pos + 1];
                    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos), Usn);
                }
                return rec;
            }
        }
    }
}
