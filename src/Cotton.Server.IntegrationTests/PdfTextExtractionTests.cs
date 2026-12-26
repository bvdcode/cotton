// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Previews.Tests.TestInfrastructure;
using Cotton.Server.IntegrationTests.Common;
using Cotton.TextExtraction;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using System.IO.Compression;
using System.Text;

namespace Cotton.Server.IntegrationTests
{
    public class PdfTextExtractionTests
    {
        private static PdfTextExtractor CreateExtractor() => new(NullLogger<PdfTextExtractor>.Instance);

        [Test]
        public async Task Extract_LimitIndexesBeginningOfFirstPage()
        {
            using MemoryStream source = new(PdfTestDocument.Create("First page", "Second page"));
            Assert.That(await CreateExtractor().ExtractAsync(source, 5),
                Is.EqualTo(new TextExtractionResult("First", true)));
        }

        [Test]
        public async Task Extract_TruncatedTextSkipsLargeSecondPage()
        {
            byte[] pdf = PdfTestDocument.Create("First page", new string('x', 2 * 1024 * 1024));
            using ReadTrackingStream source = new(new MemoryStream(pdf, writable: false));
            TextExtractionResult result = await CreateExtractor().ExtractAsync(source, 5);
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(new TextExtractionResult("First", true)));
                Assert.That(source.BytesRead, Is.LessThan(pdf.Length / 4));
                Assert.That(source.SynchronousBytesRead, Is.Zero);
                Assert.That(source.CanRead, Is.True);
            });
        }

        [Test]
        public async Task Extract_ExactLimit_DoesNotCountGeneratedTrailingLineBreak()
        {
            using MemoryStream source = new(PdfTestDocument.Create("First"));
            Assert.That(await CreateExtractor().ExtractAsync(source, 5),
                Is.EqualTo(new TextExtractionResult("First", false)));
        }

        [Test]
        public async Task Extract_ReadsAllPagesInOrder_AndKeepsSourceOpen()
        {
            using MemoryStream source = new(PdfTestDocument.Create("First page", "Second page"));
            string text = (await CreateExtractor().ExtractAsync(source)).Text;
            Assert.Multiple(() =>
            {
                Assert.That(text, Is.EqualTo($"First page{Environment.NewLine}Second page"));
                Assert.That(source.CanRead, Is.True);
            });
        }

        [Test]
        public async Task Extract_NonSeekablePdf_ReadsTextAndKeepsSourceOpen()
        {
            using MemoryStream compressed = new();
            await using (GZipStream encoder = new(compressed, CompressionMode.Compress, leaveOpen: true))
            {
                await encoder.WriteAsync(PdfTestDocument.Create("Streamed page"));
            }
            compressed.Position = 0;
            await using GZipStream source = new(compressed, CompressionMode.Decompress);

            TextExtractionResult result = await CreateExtractor().ExtractAsync(source);

            Assert.Multiple(() =>
            {
                Assert.That(result.Text, Is.EqualTo("Streamed page"));
                Assert.That(source.CanRead, Is.True);
            });
        }

        [Test]
        public async Task Extract_BlankPdf_ReturnsEmptyText()
        {
            using MemoryStream source = new(PdfTestDocument.Create(""));
            Assert.That((await CreateExtractor().ExtractAsync(source)).Text, Is.Empty);
        }

        [Test]
        public async Task Extract_InvalidPdf_ReportsUnreadableContent()
        {
            using MemoryStream source = new(Encoding.UTF8.GetBytes("not a PDF"));
            await Assert.ThrowsAsync<FileTextExtractionException>(async () => await CreateExtractor().ExtractAsync(source));
        }

        [Test]
        public async Task Extract_InterruptedStorageRead_RemainsRetryable()
        {
            using ArchiveProbeStream source = new(4096, (_, _) => throw new EndOfStreamException());
            IOException? error = await Assert.ThrowsAsync<IOException>(async () => await CreateExtractor().ExtractAsync(source));
            Assert.That(error!.InnerException, Is.TypeOf<EndOfStreamException>());
        }

        [Test]
        public async Task Extract_Cancellation_IsPropagated()
        {
            using MemoryStream source = new(PdfTestDocument.Create("Cancelled"));
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await CreateExtractor().ExtractAsync(source, cancellationToken: cancellation.Token));
        }

        [Test]
        public void Provider_ResolvesMimeCaseInsensitively_AndRejectsUnsupportedTypes()
        {
            PdfTextExtractor extractor = CreateExtractor();
            FileTextExtractorProvider provider = new([extractor]);
            Assert.That(provider.GetExtractor("APPLICATION/PDF"), Is.SameAs(extractor));
            Assert.That(provider.GetExtractor("text/plain"), Is.Null);
        }
    }
}
