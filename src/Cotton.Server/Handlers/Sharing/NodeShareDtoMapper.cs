// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Models.Dto;

namespace Cotton.Server.Handlers.Sharing
{
    internal static class NodeShareDtoMapper
    {
        public static NodeUserShareDto ToDto(NodeUserShare share)
        {
            return new NodeUserShareDto
            {
                Id = share.Id,
                CreatedAt = share.CreatedAt,
                UpdatedAt = share.UpdatedAt,
                NodeId = share.NodeId,
                UserId = share.UserId,
                Username = share.User.Username,
                Permission = share.Permission,
                NodeName = share.Node.Name,
                OwnerId = share.Node.OwnerId,
                OwnerUsername = share.Node.Owner.Username,
            };
        }
    }
}
