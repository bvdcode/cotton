// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    internal record PendingFactorRecovery(Guid UserId, Guid CodeId, string PasswordHash, TotpSetup Setup);
}
