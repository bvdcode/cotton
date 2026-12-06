// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Auth
{
    public static class AuthRateLimitPolicies
    {
        public const string Interactive = "auth.interactive";

        public const string PasswordVerification = "auth.password-verification";

        public const string Refresh = "auth.refresh";

        public const string PublicShareArchive = "public-share.archive";
    }
}
