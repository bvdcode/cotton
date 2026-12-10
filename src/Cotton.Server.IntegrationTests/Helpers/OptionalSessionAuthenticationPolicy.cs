// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Server.Auth;
using EasyExtensions.Models.Enums;

namespace Cotton.Server.IntegrationTests.Helpers
{
    internal class OptionalSessionAuthenticationPolicy : ISessionAuthenticationPolicy
    {
        public Task<bool> AllowsAsync(AuthType method, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(InstanceAuthenticationPolicy.Allows(AuthenticationPolicy.Optional, method));
        }
    }
}
