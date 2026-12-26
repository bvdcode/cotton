// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Storage.Abstractions;
using Cotton.Storage.Extensions;
using Cotton.Storage.Pipelines;
using Moq;
using System.IO.Compression;
using System.Text;

namespace Cotton.Storage.Tests.Streams
{
    [TestFixture]
    public class ConcatenatedReadStreamRangeTests
    {
        [Test]
        public async Task SeekableChunk_SeeksInBothDirectionsWithoutReopening()
        {
            byte[] data = "abcdefgh"u8.ToArray();
            Mock<MemoryStream> chunk = new(data) { CallBase = true };
            PipelineContext context = new() { ChunkLengths = new() { ["id"] = data.Length } };
            Mock<IStoragePipeline> storage = new();
            storage.Setup(s => s.ReadAsync("id", context, It.IsAny<CancellationToken>())).ReturnsAsync(chunk.Object);

            await using Stream stream = storage.Object.GetBlobStream(["id"], context);
            stream.Position = 6;
            byte[] result = new byte[2];
            await stream.ReadExactlyAsync(result.AsMemory(0, 1));
            stream.Position = 1;
            stream.ReadExactly(result, 1, 1);

            Assert.That(result, Is.EqualTo("gb"u8.ToArray()));
            chunk.Verify(s => s.Seek(It.IsAny<long>(), It.IsAny<SeekOrigin>()), Times.Exactly(2));
            storage.Verify(s => s.ReadAsync("id", context, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Test]
        public async Task CompressedChunk_ReopensOnlyForBackwardSeek()
        {
            byte[] data = new byte[150_000];
            new Random(42).NextBytes(data);
            using MemoryStream compressed = new();
            await using (ZstandardStream encoder = new(compressed, CompressionMode.Compress, leaveOpen: true))
            {
                await encoder.WriteAsync(data);
            }
            byte[] encoded = compressed.ToArray();
            PipelineContext context = new() { ChunkLengths = new() { ["id"] = data.Length } };
            Mock<IStoragePipeline> storage = new();
            storage.Setup(s => s.ReadAsync("id", context, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new ZstandardStream(new MemoryStream(encoded), CompressionMode.Decompress));

            await using Stream stream = storage.Object.GetBlobStream(["id"], context);
            byte[] result = new byte[3];
            stream.Position = 100;
            stream.ReadExactly(result, 0, 1);
            stream.Position = data.Length - 1;
            await stream.ReadExactlyAsync(result.AsMemory(1, 1));
            stream.Position = 80_000;
            stream.ReadExactly(result, 2, 1);

            Assert.That(result, Is.EqualTo(new[] { data[100], data[^1], data[80_000] }));
            storage.Verify(s => s.ReadAsync("id", context, It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        [Test]
        public async Task ConcatenatedReadStream_ReadAcrossChunkBoundariesWithSeek_NoGaps()
        {
            ConcatenatedReadStreamTestStorage storage = new();
            storage.AddData("uid1", Encoding.UTF8.GetBytes("ABC"));
            storage.AddData("uid2", Encoding.UTF8.GetBytes("DEF"));

            PipelineContext context = new PipelineContext
            {
                FileSizeBytes = 6,
                ChunkLengths = new Dictionary<string, long>
                {
                    ["uid1"] = 3,
                    ["uid2"] = 3
                }
            };

            Stream stream = storage.GetBlobStream(["uid1", "uid2"], context);
            stream.Seek(2, SeekOrigin.Begin);
            byte[] buffer = new byte[3];
            int read = await stream.ReadAsync(buffer);

            Assert.Multiple(() =>
            {
                Assert.That(read, Is.EqualTo(3));
                Assert.That(Encoding.UTF8.GetString(buffer), Is.EqualTo("CDE"));
            });
        }

        [Test]
        public async Task ConcatenatedReadStream_RandomRanges_MatchReferenceFile()
        {
            const int chunkSize = 8 * 1024 * 1024;
            const int rangeOperations = 10_000;
            Random random = new(12345);
            int fileLength = (chunkSize * 2) + 123_456;
            byte[] fileBytes = new byte[fileLength];
            random.NextBytes(fileBytes);

            ConcatenatedReadStreamTestStorage storage = new();
            List<string> uids = [];
            Dictionary<string, long> chunkLengths = new(StringComparer.OrdinalIgnoreCase);
            for (int offset = 0, index = 0; offset < fileBytes.Length; offset += chunkSize, index++)
            {
                int length = Math.Min(chunkSize, fileBytes.Length - offset);
                byte[] chunk = new byte[length];
                Buffer.BlockCopy(fileBytes, offset, chunk, 0, length);

                string uid = $"uid{index}";
                uids.Add(uid);
                chunkLengths[uid] = length;
                storage.AddData(uid, chunk);
            }

            PipelineContext context = new PipelineContext
            {
                FileSizeBytes = fileBytes.Length,
                ChunkLengths = chunkLengths,
            };

            await using Stream stream = storage.GetBlobStream([.. uids], context);
            for (int index = 0; index < rangeOperations; index++)
            {
                int start = random.Next(0, fileBytes.Length);
                int remaining = fileBytes.Length - start;
                int length = random.Next(0, remaining + 1);

                stream.Seek(start, SeekOrigin.Begin);
                byte[] buffer = new byte[length];
                await stream.ReadExactlyAsync(buffer);

                if (!buffer.AsSpan().SequenceEqual(fileBytes.AsSpan(start, length)))
                {
                    Assert.Fail($"Mismatch at op={index}, start={start}, len={length}.");
                }
            }
        }
    }
}
