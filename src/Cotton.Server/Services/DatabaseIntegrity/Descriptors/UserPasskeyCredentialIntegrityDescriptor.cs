// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;

namespace Cotton.Server.Services.DatabaseIntegrity.Descriptors
{
    /// <summary>
    /// Describes passkey credential fields protected against direct database tampering.
    /// </summary>
    /// <remarks>
    /// The signed fields are the credential binding itself: owner, credential id, public key, user handle, signature counter,
    /// authenticator identity, and backup state. The user-authored credential label is deliberately not part of the MAC.
    /// </remarks>
    public class UserPasskeyCredentialIntegrityDescriptor : DatabaseIntegrityDescriptor<UserPasskeyCredential>
    {
        public const int LatestVersion = 2;

        public override string EntityName => "user_passkey_credentials";

        public override int SchemaVersion => LatestVersion;

        public override IReadOnlyCollection<int> SupportedVersions => [1, 2];

        public override string GetEntityKey(UserPasskeyCredential entity)
        {
            return entity.Id.ToString("D");
        }

        public override void WriteCanonicalData(DatabaseIntegrityCanonicalWriter writer, UserPasskeyCredential entity, int version)
        {
            writer.WriteGuidField(nameof(entity.Id), entity.Id);
            writer.WriteGuidField(nameof(entity.UserId), entity.UserId);
            writer.WriteBytesField(nameof(entity.CredentialId), entity.CredentialId);
            writer.WriteBytesField(nameof(entity.PublicKey), entity.PublicKey);
            writer.WriteBytesField(nameof(entity.UserHandle), entity.UserHandle);
            writer.WriteInt64Field(nameof(entity.SignatureCounter), entity.SignatureCounter);
            writer.WriteStringArrayField(nameof(entity.Transports), entity.Transports);
            writer.WriteGuidField(nameof(entity.AaGuid), entity.AaGuid);
            writer.WriteBooleanField(nameof(entity.IsBackupEligible), entity.IsBackupEligible);
            writer.WriteBooleanField(nameof(entity.IsBackedUp), entity.IsBackedUp);
            // A version 1 signature can only authenticate credentials without hardware attestation.
            if (version == LatestVersion || entity.HardwareAttestationVerified)
            {
                writer.WriteBooleanField(nameof(entity.HardwareAttestationVerified), entity.HardwareAttestationVerified);
            }
        }
    }
}
