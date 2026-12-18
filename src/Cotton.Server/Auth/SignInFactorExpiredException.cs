// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using EasyExtensions.AspNetCore.Exceptions;

namespace Cotton.Server.Auth
{
    internal class SignInFactorExpiredException() : BadRequestException(Detail)
    {
        internal const string Detail = "Sign-in expired. Sign in again.";
    }
}
