// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Dto;

namespace Cotton.Server.Handlers.Sharing
{
    internal static class NodeShareDtoMapper
    {
        public static NodeUserShareDto ToDto(NodeUserShare share) => Fill(new NodeUserShareDto(), share);

        public static ReceivedNodeShareDto ToReceivedDto(NodeUserShare share)
        {
            ReceivedNodeShareDto dto = Fill(new ReceivedNodeShareDto(), share);
            dto.NodeCreatedAt = share.Node.CreatedAt;
            dto.NodeUpdatedAt = share.Node.UpdatedAt;
            if (share.MountParent?.Type == NodeType.Default)
            {
                dto.MountParentId = share.MountParentId;
                dto.MountName = share.MountName;
            }
            return dto;
        }

        private static TDto Fill<TDto>(TDto dto, NodeUserShare share) where TDto : NodeUserShareDto
        {
            dto.Id = share.Id;
            dto.CreatedAt = share.CreatedAt;
            dto.UpdatedAt = share.UpdatedAt;
            dto.NodeId = share.NodeId;
            dto.UserId = share.UserId;
            dto.Username = share.User.Username;
            dto.Permission = share.Permission;
            dto.NodeName = share.Node.Name;
            dto.OwnerId = share.Node.OwnerId;
            dto.OwnerUsername = share.Node.Owner.Username;
            return dto;
        }
    }
}
