// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions;
using Microsoft.AspNetCore.Authorization;

namespace Cotton.Server.Auth
{
    public class TwoFactorRequirementMiddleware(RequestDelegate next)
    {
        public static bool AppliesTo(HttpContext context)
        {
            Endpoint? endpoint = context.GetEndpoint();
            return endpoint?.Metadata.GetMetadata<IAuthorizeData>() is not null
                && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && endpoint.Metadata.GetMetadata<SkipTwoFactorRequirementAttribute>() is null
                && context.User.Identity?.IsAuthenticated == true;
        }

        public async Task InvokeAsync(HttpContext context, SettingsProvider settings, TwoFactorEnrollmentCache enrollment,
            CottonDbContext database, IDatabaseIntegrityVerifier integrity)
        {
            AuthenticationPolicy policy = settings.GetServerSettings().AuthenticationPolicy;
            if (policy == AuthenticationPolicy.Optional
                || (policy == AuthenticationPolicy.RequireTwoFactorExceptOpenId
                    && AuthSessionIssuer.HasOpenIdAuthentication(context.User))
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
