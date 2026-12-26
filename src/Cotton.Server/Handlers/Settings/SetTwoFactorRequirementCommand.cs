// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Server.Models.Results;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Handlers.Settings
{
    public record SetTwoFactorRequirementCommand(bool Enabled, bool ExemptOpenIdFromTwoFactor,
        Guid UserId, string? SessionId, bool HasOpenIdAuthentication, string BaseUrl) : IRequest<ActionResult>;

    public class SetTwoFactorRequirementCommandHandler(SettingsProvider settings, RecentFactorProof proof,
        UserFactors factors, CottonDbContext database, IDatabaseIntegrityVerifier integrity)
        : IRequestHandler<SetTwoFactorRequirementCommand, ActionResult>
    {
        public async Task<ActionResult> Handle(SetTwoFactorRequirementCommand request, CancellationToken cancellationToken)
        {
            bool hasRecentFactor = request.Enabled && proof.Has(request.UserId, request.SessionId)
                && await factors.IsConfiguredAsync(request.UserId, database, integrity, cancellationToken);
            bool canEnableOpenIdException = request.ExemptOpenIdFromTwoFactor && request.HasOpenIdAuthentication;
            if (request.Enabled && !hasRecentFactor && !canEnableOpenIdException)
            {
                return new ApiProblemResult(StatusCodes.Status403Forbidden,
                    "Sign in with a passkey or an authenticator code to enable this setting.", "two_factor_session_required");
            }

            if (request.Enabled && (!Uri.TryCreate(request.BaseUrl, UriKind.Absolute, out Uri? origin)
                || origin.Scheme != Uri.UriSchemeHttps))
            {
                return new ApiProblemResult(StatusCodes.Status400BadRequest,
                    "Use HTTPS to require two-factor authentication.", "two_factor_https_required");
            }

            await settings.UpdateSettingsAsync(current =>
            {
                if (!request.Enabled)
                {
                    current.AuthenticationPolicy = AuthenticationPolicy.Optional;
                }
                else
                {
                    current.AuthenticationPolicy = request.ExemptOpenIdFromTwoFactor
                        ? AuthenticationPolicy.RequireTwoFactorExceptOpenId
                        : AuthenticationPolicy.RequireTwoFactor;
                }
            }, request.BaseUrl, cancellationToken);
            return new NoContentResult();
        }
    }
}
