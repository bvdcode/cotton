// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Media;
using Mediana.Documents;
using Mediana.Documents.Pdf;
using Microsoft.Extensions.Logging;

namespace Cotton.TextExtraction
{
    public class PdfTextExtractor(ILogger<PdfTextExtractor> logger) : DocumentTextExtractor(logger)
    {
        public const string ContentType = "application/pdf";
        public const string FileExtension = ".pdf";

        public override IEnumerable<string> SupportedContentTypes => [ContentType];

        protected override async Task ReadTextAsync(Stream source, TextExtractionBuffer text, CancellationToken cancellationToken)
        {
            await using MediaReadSource input = new(source);
            try
            {
                using PdfDocument document = await PdfReader.OpenAsync(input, cancellationToken: cancellationToken);
                await foreach (DocumentTextBlock block in document.ReadTextAsync(cancellationToken: cancellationToken))
                {
                    text.AppendNormalized(block.Text);
                    text.AppendLineBreak();
                    if (text.IsTruncated)
                    {
                        break;
                    }
                }
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("Incomplete PDF syntax.", ex);
            }
        }
    }
}
