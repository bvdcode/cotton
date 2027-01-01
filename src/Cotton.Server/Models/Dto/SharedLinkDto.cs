// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Enums;
using EasyExtensions.Models.Dto;

namespace Cotton.Server.Models.Dto
{
    public class SharedLinkDto : BaseDto<Guid>
    {
        public SharedLinkKind Kind { get; init; }
        public Guid TargetId { get; init; }
        public required string Token { get; init; }
        public required string Name { get; init; }
        public required string SharedName { get; init; }
        public DateTime? ExpiresAt { get; init; }
        public bool AllowUpload { get; init; }
        public bool HideFolderContent { get; init; }
        public bool DeleteAfterUse { get; init; }
        public string? ContentType { get; init; }
        public Dictionary<string, string>? Metadata { get; init; }
    }
}
