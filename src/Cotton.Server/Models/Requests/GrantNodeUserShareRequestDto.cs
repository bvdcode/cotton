// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.ComponentModel.DataAnnotations;
using Cotton.Database.Models.Enums;

namespace Cotton.Server.Models.Requests
{
    public record GrantNodeUserShareRequestDto(
        string Username,
        [Required] [EnumDataType(typeof(NodeUserSharePermission))] NodeUserSharePermission? Permission);
}
