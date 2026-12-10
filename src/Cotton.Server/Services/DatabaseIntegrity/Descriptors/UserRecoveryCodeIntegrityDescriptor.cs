// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;

namespace Cotton.Server.Services.DatabaseIntegrity.Descriptors
{
    public class UserRecoveryCodeIntegrityDescriptor : DatabaseIntegrityDescriptor<UserRecoveryCode>
    {
        public override string EntityName => "user_recovery_codes";

        public override int SchemaVersion => 1;

        public override string GetEntityKey(UserRecoveryCode entity) => entity.Id.ToString("D");

        public override void WriteCanonicalData(DatabaseIntegrityCanonicalWriter writer, UserRecoveryCode entity, int version)
        {
            writer.WriteGuidField(nameof(entity.Id), entity.Id);
            writer.WriteGuidField(nameof(entity.UserId), entity.UserId);
            writer.WriteBytesField(nameof(entity.CodeHash), entity.CodeHash);
        }
    }
}
