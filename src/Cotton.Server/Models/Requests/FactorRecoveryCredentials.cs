// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.ComponentModel.DataAnnotations;

namespace Cotton.Server.Models.Requests
{
    public record FactorRecoveryCredentials([Required] string Username, [Required] string Password,
        [Required, MaxLength(64)] string RecoveryCode);
}
