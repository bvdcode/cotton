// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Routines;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public static class UserAccessData
    {
        public static RoutineDraftDto CreateRoutineDraft(Guid targetNodeId, string name) => new()
        {
            Name = name,
            Type = RoutineType.DeleteFiles,
            Enabled = true,
            TargetNodeId = targetNodeId,
            IntervalHours = 24,
            Settings = new DeleteFilesRoutineSettings { OlderThanDays = 30, IncludeSubfolders = true },
        };

        public static UserPasskeyCredential CreatePasskey(Guid userId, string label) => new()
        {
            UserId = userId,
            CredentialId = RandomNumberGenerator.GetBytes(32),
            PublicKey = RandomNumberGenerator.GetBytes(64),
            UserHandle = userId.ToByteArray(),
            Label = label,
        };

        public static UserExternalIdentity CreateExternalIdentity(Guid userId, string subject) => new()
        {
            UserId = userId,
            Issuer = "https://identity.example.test",
            Subject = subject,
            Provider = new OidcProvider
            {
                Name = "Identity provider",
                Slug = "identity-provider",
                Issuer = "https://identity.example.test",
                ClientId = "cotton",
                IsEnabled = true,
                DefaultRole = UserRole.User,
            },
        };

        public static async Task<IReadOnlyList<string>> CaptureAsync(CottonDbContext database, Guid userId)
        {
            List<object> rows =
            [
                .. await database.Nodes.AsNoTracking().Where(row => row.OwnerId == userId).ToListAsync(),
                .. await database.NodeFiles.AsNoTracking().Where(row => row.OwnerId == userId).ToListAsync(),
                .. await database.ChunkOwnerships.AsNoTracking().Where(row => row.OwnerId == userId).ToListAsync(),
                .. await database.DownloadTokens.AsNoTracking().Where(row => row.CreatedByUserId == userId).ToListAsync(),
                .. await database.NodeShareTokens.AsNoTracking().Where(row => row.CreatedByUserId == userId).ToListAsync(),
                .. await database.Routines.AsNoTracking().Where(row => row.OwnerId == userId).ToListAsync(),
                .. await database.RoutineRuns.AsNoTracking().Where(row => row.Routine.OwnerId == userId).ToListAsync(),
                .. await database.Notifications.AsNoTracking().Where(row => row.UserId == userId).ToListAsync(),
                .. await database.UserPasskeyCredentials.AsNoTracking().Where(row => row.UserId == userId).ToListAsync(),
                .. await database.UserExternalIdentities.AsNoTracking().Where(row => row.UserId == userId).ToListAsync(),
                .. await database.RefreshTokens.AsNoTracking().Where(row => row.UserId == userId).ToListAsync(),
                .. await database.SyncChanges.AsNoTracking().Where(row => row.OwnerId == userId).ToListAsync(),
            ];

            return [.. rows.Select(row => Describe(database, row)).Order(StringComparer.Ordinal)];
        }

        private static string Describe(CottonDbContext database, object row)
        {
            IEnumerable<string> values = database.Entry(row).Properties
                .Select(property => $"{property.Metadata.Name}={FormatValue(property.CurrentValue)}");
            return $"{database.Entry(row).Metadata.ShortName()}: {string.Join("; ", values)}";
        }

        private static string FormatValue(object? value)
            => value is IPAddress address ? address.ToString() : JsonSerializer.Serialize(value);
    }
}
