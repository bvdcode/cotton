// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services
{
    internal class HlsProbeBuffer
    {
        private const int WindowBytes = 1024;
        private const int MaxBufferedBytes = 4 * 1024 * 1024;
        private readonly Dictionary<long, (long Start, ReadOnlyMemory<byte> Bytes)> _windows = [];
        private readonly byte[] _tail = new byte[WindowBytes];
        private (long Start, ReadOnlyMemory<byte> Bytes) _latest;

        public async ValueTask<int> ReadAsync(Stream input, long offset, Memory<byte> destination, CancellationToken token)
        {
            long slot = offset / WindowBytes;
            if (!TrySlice(_latest, offset, out ReadOnlyMemory<byte> data)
                && !TrySlice(_windows.GetValueOrDefault(slot), offset, out data)
                && !TrySlice(_windows.GetValueOrDefault(slot - 1), offset, out data))
            {
                // Starting before the requested offset can restart chunk decompression.
                if (input.Position != offset)
                {
                    input.Seek(offset, SeekOrigin.Begin);
                }
                if (destination.Length >= WindowBytes)
                {
                    return await input.ReadAsync(destination, token);
                }

                // Preserve headers for keyframe checks. Once full, reuse one window for nearby reads.
                int length = (int)Math.Min(input.Length - offset, WindowBytes);
                bool retain = _windows.Count < MaxBufferedBytes / WindowBytes - 1;
                Memory<byte> buffer = retain ? new byte[length] : _tail.AsMemory(0, length);
                _latest = default;
                await input.ReadExactlyAsync(buffer, token);
                _latest = (offset, buffer);
                if (retain)
                {
                    _windows[slot] = _latest;
                }
                data = buffer;
            }

            int count = Math.Min(destination.Length, data.Length);
            data[..count].CopyTo(destination);
            return count;
        }

        private static bool TrySlice((long Start, ReadOnlyMemory<byte> Bytes) window, long offset,
            out ReadOnlyMemory<byte> data)
        {
            if (offset >= window.Start && offset - window.Start < window.Bytes.Length)
            {
                data = window.Bytes[(int)(offset - window.Start)..];
                return true;
            }
            data = default;
            return false;
        }
    }
}
