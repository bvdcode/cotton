// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using EasyExtensions.EntityFrameworkCore.Abstractions;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace Cotton.Database.Models
{
    [Table("node_user_shares")]
    [Index(nameof(NodeId), nameof(UserId), IsUnique = true)]
    [Index(nameof(UserId))]
    public class NodeUserShare : BaseEntity<Guid>
    {
        [Column("node_id")]
        public Guid NodeId { get; set; }

        [Column("user_id")]
        public Guid UserId { get; set; }

        [Column("permission")]
        public NodeUserSharePermission Permission { get; set; }

        [Column("mount_parent_id")]
        public Guid? MountParentId { get; set; }

        [Column("mount_name")]
        public string? MountName { get; set; }

        [DeleteBehavior(DeleteBehavior.Restrict)]
        public virtual Node Node { get; set; } = null!;

        [DeleteBehavior(DeleteBehavior.Restrict)]
        public virtual User User { get; set; } = null!;

        [DeleteBehavior(DeleteBehavior.Restrict)]
        public virtual Node? MountParent { get; set; }
    }
}
