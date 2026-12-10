// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;

namespace Cotton.Server.Models.Dto
{
    public record AuthenticationPolicyDto(AuthenticationPolicy Mode, bool HardwareKeyConfigured);
}
