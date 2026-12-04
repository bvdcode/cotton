// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Database.Abstractions
{
    public interface IPublicShareToken
    {
        string Token { get; }
        DateTime? ExpiresAt { get; set; }
    }
}
