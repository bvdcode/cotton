// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using Microsoft.Extensions.Logging;
using System.Xml;

namespace Cotton.TextExtraction
{
    public abstract class DocumentTextExtractor(ILogger logger) : FileTextExtractor
    {
        protected static OpenXmlPackageOptions PackageLimits { get; } = new()
        {
            MaximumInputBytes = int.MaxValue,
            MaximumPartBytes = 1024 * 1024 * 1024,
            MaximumUncompressedBytes = 4L * 1024 * 1024 * 1024,
        };

        protected override async Task ExtractAsync(Stream source, TextExtractionBuffer text, CancellationToken cancellationToken)
        {
            try
            {
                await using SeekableReadStream seekable = await SeekableReadStream.OpenAsync(source, cancellationToken);
                await ReadTextAsync(seekable.Stream, text, cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or XmlException)
            {
                logger.LogWarning(ex, "Unable to extract document text with {Extractor}.", GetType().Name);
                throw new FileTextExtractionException("Unable to read document text.", ex);
            }
        }

        protected abstract Task ReadTextAsync(Stream source, TextExtractionBuffer text, CancellationToken cancellationToken);
    }
}
