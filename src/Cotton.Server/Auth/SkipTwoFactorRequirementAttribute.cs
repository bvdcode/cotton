// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Auth
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class SkipTwoFactorRequirementAttribute : Attribute;
}
