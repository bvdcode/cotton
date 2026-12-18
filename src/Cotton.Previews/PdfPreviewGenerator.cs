// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Mediana.Core.Memory;
using Mediana.Documents.Pdf;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using PixelBuffer = Mediana.Drawing.PixelBuffer;

namespace Cotton.Previews
{
    public class PdfPreviewGenerator(Color? backgroundColor = null) : IPreviewGenerator
    {
        private const int RenderTimeoutSeconds = 20;
        private const int MaximumDpi = 2400;
        private const int MaxSupersampledSize = 2048;
        private const int MaxSourceBytes = 128 * 1024 * 1024;
        private const int MaxImageBytes = 128 * 1024 * 1024;
        private const int MaxWorkingBytes = 256 * 1024 * 1024;
        private static readonly PdfReaderOptions ReaderOptions = new()
        {
            MaximumInputBytes = MaxSourceBytes,
            MaximumDecodedBytes = 128 * 1024 * 1024,
            MaximumImageBytes = MaxImageBytes,
            MaximumImagePixels = 16_777_216,
            MaximumOperations = 1_000_000,
            MaximumDepth = 128,
            Text = new()
            {
                SubstituteMissingFonts = true,
            },
        };

        public string Id => "pdf";

        public int Version => 3;

        public int Priority => 0;

        public IEnumerable<string> SupportedContentTypes => ["application/pdf"];

        public async Task<byte[]> GeneratePreviewWebPAsync(Stream stream, int size)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(RenderTimeoutSeconds));
            MediaBufferAllocator buffers = new(MaxWorkingBytes);
            PdfReaderOptions options = ReaderOptions with { ImageAllocator = buffers };
            await using MediaReadSource? input = stream.CanSeek ? new(stream) : null;
            using PdfDocument document = input is null
                ? await PdfReader.ReadAsync(stream, options, timeout.Token).ConfigureAwait(false)
                : await PdfReader.OpenAsync(input, options, timeout.Token).ConfigureAwait(false);
            if (document.PageCount == 0)
            {
                throw new InvalidOperationException("PDF has no pages.");
            }

            PdfPageInfo page = await document.LoadPageInfoAsync(1, timeout.Token).ConfigureAwait(false);
            Rgba32 background = backgroundColor.GetValueOrDefault(Color.Transparent).ToPixel<Rgba32>();
            using PixelBuffer pixels = await PdfRenderer.RenderPageAsync(document, 1, new PdfRenderOptions
            {
                Dpi = Math.Min(MaximumDpi, size * 72d / Math.Max(page.Width, page.Height)),
                MaximumWidth = size,
                MaximumHeight = size,
                Supersampling = size <= MaxSupersampledSize ? 2 : 1,
                Background = new Mediana.Drawing.Rgba32(background.R, background.G, background.B, background.A),
            }, timeout.Token, buffers).ConfigureAwait(false);
            using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(pixels.Pixels.Span, pixels.Width, pixels.Height);
            return await ImagePreviewGenerator.EncodeMaxResizedWebpAsync(image, size).ConfigureAwait(false);
        }
    }
}
