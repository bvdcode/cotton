// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;

namespace Cotton.Server.Services.DatabaseIntegrity.Descriptors
{
    public class NodeUserShareIntegrityDescriptor : DatabaseIntegrityDescriptor<NodeUserShare>
    {
        public const int LatestVersion = 1;

        public override string EntityName => "node_user_shares";

        public override int SchemaVersion => LatestVersion;

        public override string GetEntityKey(NodeUserShare entity) => entity.Id.ToString("D");

        public override void WriteCanonicalData(
            DatabaseIntegrityCanonicalWriter writer,
            NodeUserShare entity,
            int version)
        {
            if (version != LatestVersion)
            {
                throw new ArgumentOutOfRangeException(nameof(version), version, "Unsupported share signature version.");
            }

            writer.WriteGuidField(nameof(entity.Id), entity.Id);
            writer.WriteGuidField(nameof(entity.NodeId), entity.NodeId);
            writer.WriteGuidField(nameof(entity.UserId), entity.UserId);
            writer.WriteInt32Field(nameof(entity.Permission), (int)entity.Permission);
        }
    }
}
