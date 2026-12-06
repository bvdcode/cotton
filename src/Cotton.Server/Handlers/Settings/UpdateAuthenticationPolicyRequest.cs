// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Auth;
using Cotton.Server.Providers;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Cotton.Server.Handlers.Settings
{
    public record UpdateAuthenticationPolicyRequest(Guid UserId, AuthenticationPolicy Mode, string BaseUrl) : IRequest;

    public class UpdateAuthenticationPolicyRequestHandler(
        CottonDbContext database,
        SettingsProvider settings,
        InstanceAuthenticationPolicy currentPolicy,
        HardwarePasskeyPolicy hardware,
        IDatabaseIntegrityVerifier integrity) : IRequestHandler<UpdateAuthenticationPolicyRequest>
    {
        public async Task Handle(UpdateAuthenticationPolicyRequest request, CancellationToken cancellationToken)
        {
            if (!Enum.IsDefined(request.Mode))
            {
                throw new BadRequestException<CottonServerSettings>("Invalid authentication policy.");
            }

            await using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            AuthenticationPolicy current = await currentPolicy.GetAsync(cancellationToken);
            if (current == request.Mode)
            {
                return;
            }

            User admin = await database.Users.FindAsync([request.UserId], cancellationToken)
                ?? throw new EntityNotFoundException<User>("Administrator not found.");
            integrity.RequireValid(database, admin, "auth.update-policy-user");
            if (admin.Role != UserRole.Admin)
            {
                throw new BadRequestException<User>("Only an administrator can change the authentication policy.");
            }

            await RequireEnrollmentAsync(admin, request.Mode, cancellationToken);
            await settings.SetPropertyAsync(x => x.AuthenticationPolicy, request.Mode, request.BaseUrl, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        private async Task RequireEnrollmentAsync(User admin, AuthenticationPolicy mode, CancellationToken cancellationToken)
        {
            if (mode == AuthenticationPolicy.Optional || (mode == AuthenticationPolicy.RequireTwoFactor
                && admin.IsTotpEnabled && admin.TotpSecretEncrypted is not null
                && admin.TotpFailedAttempts < settings.GetServerSettings().TotpMaxFailedAttempts
                && !string.IsNullOrEmpty(admin.PasswordPhc)))
            {
                return;
            }

            if (mode == AuthenticationPolicy.RequireHardwareKey && !hardware.IsConfigured)
            {
                throw new BadRequestException<CottonServerSettings>("Configure trusted FIDO2 hardware models and attestation roots first.");
            }

            if (await currentPolicy.HasEligiblePasskeyAsync(admin.Id, mode, excludedId: null, cancellationToken))
            {
                return;
            }

            string message = mode == AuthenticationPolicy.RequireHardwareKey
                ? "Register an approved hardware security key before enabling this policy."
                : "Set up an authenticator app or register a passkey before requiring two-factor authentication.";
            throw new BadRequestException<CottonServerSettings>(message);
        }
    }
}
