// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using EasyExtensions.Models.Dto;

namespace Cotton.Server.Models.Dto
{
    public class NodeUserShareDto : BaseDto<Guid>
    {
        public Guid NodeId { get; set; }

        public Guid UserId { get; set; }

        public string Username { get; set; } = null!;

        public NodeUserSharePermission Permission { get; set; }

        public string NodeName { get; set; } = null!;

        public Guid OwnerId { get; set; }

        public string OwnerUsername { get; set; } = null!;
    }
}
