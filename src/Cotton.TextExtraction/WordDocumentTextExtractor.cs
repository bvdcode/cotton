// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Documents;
using Mediana.Documents.Word;
using Mediana.IO;
using Microsoft.Extensions.Logging;

namespace Cotton.TextExtraction
{
    public class WordDocumentTextExtractor(ILogger<WordDocumentTextExtractor> logger) : DocumentTextExtractor(logger)
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        private const int MaximumSourceBytes = 64 * 1024 * 1024;

        public override IEnumerable<string> SupportedContentTypes => [ContentType];

        protected override async Task ReadTextAsync(Stream source, TextExtractionBuffer text, CancellationToken cancellationToken)
        {
            byte[] input = await BoundedStreamReader.ReadAsync(source, MaximumSourceBytes, cancellationToken);
            IEnumerable<DocumentTextBlock> blocks = WordTextReader.Read(input,
                new() { IncludeHeaders = true, IncludeFooters = true }, PackageLimits, cancellationToken);
            text.AppendLines(blocks.Select(block => block.Text), cancellationToken);
        }
    }
}
