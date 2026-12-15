// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews.Tests.TestInfrastructure;
using Cotton.Server.Services;
using Mediana.IO;

namespace Cotton.Server.IntegrationTests
{
    public class HlsByteSourceTests
    {
        [Test]
        public async Task Playback_InterleavedTracksCanRevisitNearbyPagesWithoutReadingTheChunkAgain()
        {
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            byte[] bytes = new byte[1024 * 1024 + 11];
            new Random(71).NextBytes(bytes);
            using ReadTrackingStream stream = new(new MemoryStream(bytes));
            await using HlsByteSource source = new(stream);
            source.BeginStreaming();
            byte[] packet = new byte[128];

            const int boundary = 64 * 1024;
            await source.ReadExactlyAtAsync(boundary - 32, packet, token);
            Assert.That(packet, Is.EqualTo(bytes[(boundary - 32)..(boundary + 96)]));
            await source.ReadExactlyAtAsync(4 * boundary, packet, token);
            long before = stream.BytesRead;
            await source.ReadExactlyAtAsync(12, packet, token);
            Assert.That(packet, Is.EqualTo(bytes[12..140]));
            Assert.That(stream.BytesRead, Is.EqualTo(before));

            Assert.That(await source.ReadAtAsync(bytes.Length - 11, packet, token), Is.EqualTo(11));
            Assert.That(packet[..11], Is.EqualTo(bytes[^11..]));
            await source.ReadExactlyAtAsync(12, packet, token);
            Assert.That(packet, Is.EqualTo(bytes[12..140]));
        }

        [Test]
        public async Task IndexReads_ReuseUnalignedHeadersUntilDetached()
        {
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            byte[] bytes = new byte[256 * 1024];
            new Random(42).NextBytes(bytes);
            using ReadTrackingStream stream = new(new MemoryStream(bytes));
            await using HlsByteSource source = new(stream);
            byte[] header = new byte[260];

            await source.ReadExactlyAtAsync(1020, header, token);
            await source.ReadExactlyAtAsync(128 * 1024, header, token);
            long before = stream.BytesRead;
            Assert.That(before, Is.LessThanOrEqualTo(2048));
            await source.ReadExactlyAtAsync(1028, header, token);
            Assert.That(stream.BytesRead, Is.EqualTo(before));
            Assert.That(header, Is.EqualTo(bytes[1028..1288]));

            await source.ReadExactlyAtAsync(2000, header, token);
            Assert.That(header, Is.EqualTo(bytes[2000..2260]));
            await source.DetachAsync();
            source.Attach(new MemoryStream(new byte[bytes.Length]));
            await source.ReadExactlyAtAsync(1028, header, token);
            Assert.That(header, Is.All.Zero);
        }

        [Test]
        public async Task LargeIndex_ReusesNearbyBytesAfterFillingTheBufferAndRespectsEof()
        {
            CancellationToken token = TestContext.CurrentContext.CancellationToken;
            byte[] bytes = new byte[5 * 1024 * 1024 + 3];
            new Random(17).NextBytes(bytes);
            using ReadTrackingStream stream = new(new MemoryStream(bytes));
            await using HlsByteSource source = new(stream);
            byte[] header = new byte[8];
            for (int offset = 0; offset < bytes.Length - header.Length; offset += 1024)
            {
                await source.ReadExactlyAtAsync(offset, header, token);
            }
            long before = stream.BytesRead;
            int last = bytes.Length - 15;
            await source.ReadExactlyAtAsync(last, header, token);
            Assert.That(header, Is.EqualTo(bytes[last..(last + header.Length)]));
            Assert.That(stream.BytesRead, Is.EqualTo(before));

            Assert.That(await source.ReadAtAsync(bytes.Length - 3, header, token), Is.EqualTo(3));
            Assert.That(header[..3], Is.EqualTo(bytes[^3..]));
            Assert.That(await source.ReadAtAsync(bytes.Length - 1, header, token), Is.EqualTo(1));
            Assert.That(await source.ReadAtAsync(bytes.Length, header, token), Is.Zero);
            await source.ReadExactlyAtAsync(0, header, token);
            Assert.That(header, Is.EqualTo(bytes[..8]));
            Assert.That(stream.BytesRead, Is.EqualTo(before + 3));
        }
    }
}
