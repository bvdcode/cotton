// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests.Helpers
{
    public record ForeignAccessCase(
        EndpointKey Endpoint,
        string Path,
        object? Body = null,
        HttpStatusCode Expected = HttpStatusCode.NotFound)
    {
        public override string ToString() => $"{Endpoint.Method} {Path}";
    }
}
