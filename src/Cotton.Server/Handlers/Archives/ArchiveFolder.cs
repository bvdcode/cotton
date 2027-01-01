// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Handlers.Archives
{
    internal record ArchiveFolder(Guid Id, Guid OwnerId, Guid LayoutId, string Path);
}
