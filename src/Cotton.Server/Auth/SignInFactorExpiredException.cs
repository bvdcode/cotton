// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Auth
{
    internal class SignInFactorExpiredException() : Exception(Detail)
    {
        internal const string Detail = "Sign-in expired. Sign in again.";
    }
}
