// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.ComponentModel.DataAnnotations;

namespace Cotton.Server.Models.Requests
{
    public record MergeDuplicateFilesRequestDto(
        Guid SourceParentId,
        Guid TargetParentId,
        [Required, MinLength(1), MaxLength(1000)] MergeDuplicateFileDto[] Files,
        bool RemoveSource = false);
}
