// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Auth
{
    internal record PendingFactorSignIn(Guid UserId, string PasswordHash, bool TrustDevice, string ReturnUrl)
    {
        private int _finished;
        public bool TryFinish() => Interlocked.Exchange(ref _finished, 1) == 0;
    }
}
