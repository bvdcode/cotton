// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Database.Models.Enums;
using Cotton.Server.Auth;
using Cotton.Server.Helpers;
using Cotton.Server.Models.Results;
using Cotton.Server.Providers;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.AspNetCore.Mvc;
using System.Data;

namespace Cotton.Server.Handlers.Settings
{
    public record UpdateAuthenticationPolicyRequest(Guid UserId, AuthenticationPolicy Mode, string BaseUrl) : IRequest<ActionResult>;

    public class UpdateAuthenticationPolicyRequestHandler(
        CottonDbContext database,
        SettingsProvider settings,
        InstanceAuthenticationPolicy currentPolicy,
        HardwarePasskeyPolicy hardware,
        IDatabaseIntegrityVerifier integrity) : IRequestHandler<UpdateAuthenticationPolicyRequest, ActionResult>
    {
        public async Task<ActionResult> Handle(UpdateAuthenticationPolicyRequest request, CancellationToken cancellationToken)
        {
            if (!Enum.IsDefined(request.Mode))
            {
                return new ApiProblemResult(StatusCodes.Status400BadRequest, "Invalid authentication policy.", "invalid_authentication_policy");
            }

            await using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            AuthenticationPolicy current = await currentPolicy.GetAsync(cancellationToken);
            if (current == request.Mode)
            {
                return new NoContentResult();
            }

            User admin = await database.Users.FindAsync([request.UserId], cancellationToken)
                ?? throw new EntityNotFoundException<User>("Administrator not found.");
            integrity.RequireValid(database, admin, "auth.update-policy-user");
            if (admin.Role != UserRole.Admin)
            {
                throw new BadRequestException<User>("Only an administrator can change the authentication policy.");
            }

            ApiProblemResult? enrollmentProblem = await GetEnrollmentProblemAsync(admin, request.Mode, cancellationToken);
            if (enrollmentProblem is not null)
            {
                return enrollmentProblem;
            }

            await settings.SetPropertyAsync(x => x.AuthenticationPolicy, request.Mode, request.BaseUrl, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new NoContentResult();
        }

        private async Task<ApiProblemResult?> GetEnrollmentProblemAsync(User admin, AuthenticationPolicy mode, CancellationToken cancellationToken)
        {
            if (mode == AuthenticationPolicy.Optional || (mode == AuthenticationPolicy.RequireTwoFactor
                && TotpHelpers.CanSignIn(admin, settings.GetServerSettings().TotpMaxFailedAttempts)))
            {
                return null;
            }

            if (mode == AuthenticationPolicy.RequireHardwareKey && !hardware.IsConfigured)
            {
                return new ApiProblemResult(StatusCodes.Status400BadRequest,
                    "Configure trusted FIDO2 hardware models and attestation roots first.", "hardware_key_configuration_required");
            }

            if (await currentPolicy.HasEligiblePasskeyAsync(admin.Id, mode, excludedId: null, cancellationToken))
            {
                return null;
            }

            return mode == AuthenticationPolicy.RequireHardwareKey
                ? new ApiProblemResult(StatusCodes.Status400BadRequest,
                    "Register an approved hardware security key before enabling this policy.", "hardware_key_enrollment_required")
                : new ApiProblemResult(StatusCodes.Status400BadRequest,
                    "Set up an authenticator app or register a passkey before requiring two-factor authentication.", "mfa_enrollment_required");
        }
    }
}
