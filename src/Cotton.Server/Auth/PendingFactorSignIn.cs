// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Auth
{
    internal record PendingFactorSignIn(string AttemptId, Guid UserId, string PasswordHash, bool TrustDevice, string ReturnUrl);
}
