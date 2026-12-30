// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;

namespace Cotton.Topology
{
    public record NodeLineageEntry(Guid Id, Guid? ParentId, Guid OwnerId, Guid LayoutId, string Name, NodeType Type);
}
