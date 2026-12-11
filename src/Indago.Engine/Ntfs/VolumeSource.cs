// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/Ntfs/VolumeSource.cs); the dates and cards below are Roda's.
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Indago.Engine.Ntfs
{
    /// <summary>Raw bytes of a volume. Offsets and lengths given by the reader are always whole sectors.</summary>
    public interface IVolumeSource : IDisposable
    {
        /// <summary>Fills <paramref name="buffer"/> from <paramref name="offset"/>; returns the bytes read.</summary>
        int Read(Span<byte> buffer, long offset);
    }

    /// <summary>A volume opened with <c>\\.\X:</c>, read only.</summary>
    public sealed class HandleVolumeSource : IVolumeSource
    {
        private readonly SafeFileHandle _handle;

        public HandleVolumeSource(SafeFileHandle handle) { _handle = handle; }

        public static HandleVolumeSource Open(char drive) => new HandleVolumeSource(NativeMethods.OpenVolume(drive));

        internal SafeFileHandle Handle => _handle;

        public unsafe int Read(Span<byte> buffer, long offset)
        {
            int total = 0;
            fixed (byte* p = buffer)
            {
                while (total < buffer.Length)
                {
                    long at = offset + total;
                    var ov = new NativeMethods.NativeOverlapped
                    {
                        OffsetLow = (uint)(at & 0xFFFFFFFF),
                        OffsetHigh = (uint)(at >> 32)
                    };
                    if (!NativeMethods.ReadFile(_handle, p + total, buffer.Length - total, out int read, ref ov))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == NativeMethods.ERROR_HANDLE_EOF) break;
                        throw new Win32Exception(error);
                    }
                    if (read == 0) break;
                    total += read;
                }
            }
            return total;
        }

        public void Dispose() => _handle.Dispose();
    }

    /// <summary>A volume image held in memory (used by the tests).</summary>
    public sealed class MemoryVolumeSource : IVolumeSource
    {
        private readonly byte[] _image;

        public MemoryVolumeSource(byte[] image) { _image = image; }

        public int Read(Span<byte> buffer, long offset)
        {
            if (offset >= _image.Length) return 0;
            int n = (int)Math.Min(buffer.Length, _image.Length - offset);
            _image.AsSpan((int)offset, n).CopyTo(buffer);
            return n;
        }

        public void Dispose() { }
    }
}
