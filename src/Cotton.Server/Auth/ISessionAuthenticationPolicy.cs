// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using EasyExtensions.Models.Enums;

namespace Cotton.Server.Auth
{
    internal interface ISessionAuthenticationPolicy
    {
        Task<bool> AllowsAsync(AuthType method, CancellationToken cancellationToken);
    }
}
