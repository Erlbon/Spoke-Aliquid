// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/Ntfs/MftReader.cs); the dates and cards below are Roda's.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Indago.Engine.Ntfs
{
    /// <summary>
    /// Reads every record of a volume's $MFT in large sequential chunks, straight from the volume. Read-only.
    /// </summary>
    public sealed class MftReader
    {
        private const int ChunkBytes = 4 * 1024 * 1024;

        private readonly IVolumeSource _source;
        private List<(long Vcn, DataRun Run)> _extents; // each run with the VCN it starts at

        public NtfsBootSector Boot { get; private set; }
        public long RecordCount { get; private set; }

        public MftReader(IVolumeSource source) { _source = source; }

        /// <summary>Reads the boot sector and the $MFT's own record. Throws <see cref="InvalidDataException"/> when not NTFS.</summary>
        public void Open()
        {
            var first = new byte[4096];
            _source.Read(first, 0);
            Boot = NtfsBootSector.Parse(first) ?? throw new InvalidDataException("Not an NTFS volume.");

            int recSize = Boot.RecordSize;
            var rec0 = ReadRaw(Boot.MftLcn * Boot.ClusterSize, recSize);
            if (!MftRecordParser.ApplyFixup(rec0, Boot.BytesPerSector))
                throw new InvalidDataException("The first record of the file table is damaged.");

            var pieces = MftRecordParser.ReadDataRuns(rec0);
            long realSize = pieces.Where(p => p.LowestVcn == 0).Select(p => p.RealSize).DefaultIfEmpty(-1).First();
            if (realSize <= 0) throw new InvalidDataException("The file table has no data runs.");
            SetExtents(pieces);

            // A very fragmented $MFT keeps more runs in extension records listed in its $ATTRIBUTE_LIST.
            foreach (long extra in MftRecordParser.AttributeListDataRecords(rec0, 0))
            {
                var buf = new byte[recSize];
                if (ReadVirtual(extra * recSize, buf) < recSize) continue;
                if (!MftRecordParser.ApplyFixup(buf, Boot.BytesPerSector)) continue;
                pieces.AddRange(MftRecordParser.ReadDataRuns(buf).Where(p => p.LowestVcn != 0));
                SetExtents(pieces);
            }

            RecordCount = realSize / recSize;
        }

        private void SetExtents(List<(long LowestVcn, List<DataRun> Runs, long RealSize)> pieces)
        {
            _extents = new List<(long, DataRun)>();
            foreach (var piece in pieces.OrderBy(p => p.LowestVcn))
            {
                long vcn = piece.LowestVcn;
                foreach (var run in piece.Runs)
                {
                    _extents.Add((vcn, run));
                    vcn += run.Length;
                }
            }
        }

        /// <summary>
        /// Calls <paramref name="onRecord"/> for every record that parses (in use or not); the same
        /// <see cref="MftRecord"/> object is reused between calls. <paramref name="progress"/> gets 0..1.
        /// </summary>
        public void ReadAll(Action<MftRecord> onRecord, CancellationToken cancel = default, Action<double> progress = null)
        {
            if (Boot == null) Open();
            int recSize = Boot.RecordSize;
            long total = RecordCount * recSize;
            int chunk = ChunkBytes - ChunkBytes % recSize;
            var buffer = new byte[chunk];
            var record = new MftRecord();

            for (long pos = 0; pos < total; pos += chunk)
            {
                cancel.ThrowIfCancellationRequested();
                int want = (int)Math.Min(chunk, total - pos);
                int got = ReadVirtual(pos, buffer.AsSpan(0, want));
                int records = got / recSize;
                long firstRecord = pos / recSize;
                for (int i = 0; i < records; i++)
                {
                    var span = buffer.AsSpan(i * recSize, recSize);
                    if (!MftRecordParser.ApplyFixup(span, Boot.BytesPerSector)) continue;
                    if (MftRecordParser.Parse(span, firstRecord + i, record)) onRecord(record);
                }
                progress?.Invoke((double)(pos + want) / total);
            }
        }

        /// <summary>Reads bytes of the $MFT's data stream (VCN space) into <paramref name="dest"/>; sparse parts read as zero.</summary>
        private int ReadVirtual(long vpos, Span<byte> dest)
        {
            int cluster = Boot.ClusterSize;
            int done = 0;
            while (done < dest.Length)
            {
                long at = vpos + done;
                long vcn = at / cluster;
                int inCluster = (int)(at % cluster);
                int idx = FindExtent(vcn);
                if (idx < 0) break;
                var (startVcn, run) = _extents[idx];
                long runBytesLeft = (startVcn + run.Length - vcn) * cluster - inCluster;
                int n = (int)Math.Min(dest.Length - done, runBytesLeft);
                var part = dest.Slice(done, n);
                if (run.Lcn < 0)
                {
                    part.Clear();
                }
                else
                {
                    long physical = (run.Lcn + (vcn - startVcn)) * cluster + inCluster;
                    ReadAligned(physical, part);
                }
                done += n;
            }
            return done;
        }

        private int FindExtent(long vcn)
        {
            int lo = 0, hi = _extents.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                var (start, run) = _extents[mid];
                if (vcn < start) hi = mid - 1;
                else if (vcn >= start + run.Length) lo = mid + 1;
                else return mid;
            }
            return -1;
        }

        /// <summary>Raw volume reads must start and end on sector boundaries; this widens the read when they do not.</summary>
        private void ReadAligned(long offset, Span<byte> dest)
        {
            int sector = Boot.BytesPerSector;
            long start = offset - offset % sector;
            long end = offset + dest.Length;
            if (end % sector != 0) end += sector - end % sector;
            if (start == offset && end == offset + dest.Length)
            {
                int got = _source.Read(dest, offset);
                if (got < dest.Length) dest.Slice(got).Clear();
                return;
            }
            var tmp = new byte[end - start];
            int read = _source.Read(tmp, start);
            if (read < tmp.Length) tmp.AsSpan(read).Clear();
            tmp.AsSpan((int)(offset - start), dest.Length).CopyTo(dest);
        }

        private byte[] ReadRaw(long offset, int length)
        {
            var buf = new byte[length];
            if (Boot != null) ReadAligned(offset, buf);
            else _source.Read(buf, offset);
            return buf;
        }
    }
}
