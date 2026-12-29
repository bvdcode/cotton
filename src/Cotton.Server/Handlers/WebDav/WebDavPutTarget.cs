// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Services.WebDav;

namespace Cotton.Server.Handlers.WebDav
{
    public record WebDavPutTarget(
        WebDavResolveResult Existing,
        WebDavParentResult Parent,
        string ResourceName,
        bool Created);
}
