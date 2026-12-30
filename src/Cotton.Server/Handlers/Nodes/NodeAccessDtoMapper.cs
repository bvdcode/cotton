// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Nodes;
using Cotton.Server.Models;
using Mapster;

namespace Cotton.Server.Handlers.Nodes
{
    internal static class NodeAccessDtoMapper
    {
        public static NodeDto ToDto(Node node, NodeAccess access)
        {
            NodeDto dto = node.Adapt<NodeDto>();
            if (access.SharedRootId == node.Id)
            {
                dto.ParentId = null;
            }
            return dto;
        }
    }
}
