// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.Models.Enums;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Cotton.Server.Auth
{
    public class InstanceAuthenticationPolicy(
        CottonDbContext database,
        IDatabaseIntegrityVerifier integrity,
        HardwarePasskeyPolicy hardware) : ISessionAuthenticationPolicy
    {
        internal const string AuthenticationMethodClaim = "cotton_auth_method";

        public async Task<AuthenticationPolicy> GetAsync(CancellationToken cancellationToken)
        {
            AuthenticationPolicy? configuredPolicy = await database.ServerSettings
                .AsNoTracking()
                .OrderByDescending(settings => settings.CreatedAt)
                .Select(settings => (AuthenticationPolicy?)settings.AuthenticationPolicy)
                .FirstOrDefaultAsync(cancellationToken);

            return configuredPolicy ?? AuthenticationPolicy.Optional;
        }

        public async Task<bool> AllowsAsync(AuthType method, CancellationToken cancellationToken)
        {
            AuthenticationPolicy policy = await GetAsync(cancellationToken);
            return Allows(policy, method);
        }

        public async Task<bool> HasEligiblePasskeyAsync(Guid userId, AuthenticationPolicy mode, Guid? excludedId, CancellationToken cancellationToken)
        {
            List<UserPasskeyCredential> credentials = await database.UserPasskeyCredentials
                .Where(credential => credential.UserId == userId && credential.Id != excludedId)
                .ToListAsync(cancellationToken);
            foreach (UserPasskeyCredential credential in credentials)
            {
                integrity.RequireValid(database, credential, "auth.policy-enrollment");
                AuthType method = hardware.Accepts(credential) ? AuthType.Fido2 : AuthType.WebAuthn;
                if (Allows(mode, method))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool Allows(AuthenticationPolicy policy, AuthType method) => policy switch
        {
            AuthenticationPolicy.Optional => true,
            AuthenticationPolicy.RequireTwoFactor => method is AuthType.TimeBasedOneTimePassword or AuthType.WebAuthn or AuthType.Fido2,
            AuthenticationPolicy.RequireHardwareKey => method is AuthType.Fido2,
            _ => throw new InvalidOperationException("Unknown instance authentication policy."),
        };

        internal static AuthType GetSessionMethod(ClaimsPrincipal? principal)
        {
            return Enum.TryParse(principal?.FindFirstValue(AuthenticationMethodClaim), out AuthType method)
                ? method
                : AuthType.Unknown;
        }
    }
}
