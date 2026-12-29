// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests.Helpers
{
    public record EndpointKey(string Method, string Route)
    {
        public override string ToString() => $"{Method} {Route}";
    }
}
