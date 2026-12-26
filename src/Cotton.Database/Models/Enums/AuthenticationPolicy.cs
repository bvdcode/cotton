// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Database.Models.Enums
{
    public enum AuthenticationPolicy
    {
        Optional = 0,
        RequireTwoFactor = 1,
        RequireHardwareKey = 2,
        RequireTwoFactorExceptOpenId = 3,
    }
}
