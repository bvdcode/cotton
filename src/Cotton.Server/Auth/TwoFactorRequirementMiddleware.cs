// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Authorization;

namespace Cotton.Server.Auth
{
    public class TwoFactorRequirementMiddleware(RequestDelegate next)
    {
        public async Task InvokeAsync(HttpContext context, SettingsProvider settings, TwoFactorEnrollmentCache enrollment,
            CottonDbContext database, IDatabaseIntegrityVerifier integrity)
        {
            Endpoint? endpoint = context.GetEndpoint();
            if (endpoint?.Metadata.GetMetadata<IAuthorizeData>() is null
                || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetMetadata<SkipTwoFactorRequirementAttribute>() is not null
                || context.User.Identity?.IsAuthenticated != true
                || context.User.IsInRole(nameof(UserRole.Admin)))
            {
                await next(context);
                return;
            }

            AuthenticationPolicy policy = settings.GetServerSettings().AuthenticationPolicy;
            if (policy == AuthenticationPolicy.Optional
                || (policy == AuthenticationPolicy.RequireTwoFactorExceptOpenId
                    && context.User.HasClaim(AuthSessionIssuer.AuthenticationMethodClaim, nameof(AuthType.OpenIdConnect)))
                || await enrollment.IsConfiguredAsync(context.User.GetUserId(), database, integrity, context.RequestAborted))
            {
                await next(context);
                return;
            }

            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                detail: "Set up two-factor authentication to continue.", instance: context.Request.Path,
                extensions: new Dictionary<string, object?> { ["code"] = "mfa_setup_required" }).ExecuteAsync(context);
        }
    }
}
