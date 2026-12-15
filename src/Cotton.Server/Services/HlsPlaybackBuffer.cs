// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services
{
    internal class HlsPlaybackBuffer
    {
        // Audio and video advance independently through interleaved packets.
        private const int PageBytes = 64 * 1024;
        private const int PageCount = 8;
        private readonly (long Start, byte[]? Buffer)[] _pages = new (long, byte[]?)[PageCount];

        public async ValueTask<int> ReadAsync(Stream input, long offset, Memory<byte> destination, CancellationToken token)
        {
            long page = offset / PageBytes;
            long start = page * PageBytes;
            int length = (int)Math.Min(PageBytes, input.Length - start);
            int slot = (int)(page % PageCount);
            (long storedStart, byte[]? buffer) = _pages[slot];
            if (buffer is null || storedStart != start)
            {
                if (input.Position != start)
                {
                    input.Seek(start, SeekOrigin.Begin);
                }
                _pages[slot] = default;
                buffer ??= new byte[PageBytes];
                await input.ReadExactlyAsync(buffer.AsMemory(0, length), token);
                _pages[slot] = (start, buffer);
            }

            int relative = (int)(offset - start);
            int count = Math.Min(destination.Length, length - relative);
            buffer.AsMemory(relative, count).CopyTo(destination);
            return count;
        }
    }
}
