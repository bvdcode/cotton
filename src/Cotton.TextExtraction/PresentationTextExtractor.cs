// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Presentation;
using Microsoft.Extensions.Logging;

namespace Cotton.TextExtraction
{
    public class PresentationTextExtractor(ILogger<PresentationTextExtractor> logger) : DocumentTextExtractor(logger)
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

        public override IEnumerable<string> SupportedContentTypes => [ContentType];

        protected override async Task ReadTextAsync(Stream source, TextExtractionBuffer text, CancellationToken cancellationToken)
        {
            await using PresentationDocument document = await PresentationReader.OpenAsync(source,
                new() { Package = PackageLimits }, leaveOpen: true, cancellationToken: cancellationToken);
            text.AppendLines(document.ReadText(new() { IncludeSpeakerNotes = true }, cancellationToken)
                .Select(block => block.Text), cancellationToken);
        }
    }
}
