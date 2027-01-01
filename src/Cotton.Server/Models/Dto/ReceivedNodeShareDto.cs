// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Models.Dto
{
    public class ReceivedNodeShareDto : NodeUserShareDto
    {
        public DateTime NodeCreatedAt { get; set; }

        public DateTime NodeUpdatedAt { get; set; }

        public Guid? MountParentId { get; set; }

        public string? MountName { get; set; }
    }
}
