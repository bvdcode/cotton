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
            switch (settings.GetServerSettings().AuthenticationPolicy)
            {
                case AuthenticationPolicy.Optional:
                case AuthenticationPolicy.RequireTwoFactorExceptOpenId when AuthSessionIssuer.HasOpenIdAuthentication(context.User):
                    break;
                case AuthenticationPolicy.RequireTwoFactor:
                case AuthenticationPolicy.RequireTwoFactorExceptOpenId:
                    if (!await enrollment.IsConfiguredAsync(context.User.GetUserId(), database, integrity, context.RequestAborted))
                    {
                        await DenyAsync(context, "mfa_setup_required", "Set up two-factor authentication to continue.");
                        return;
                    }
                    break;
                case AuthenticationPolicy.RequireHardwareKey:
                default:
                    await DenyAsync(context, "unsupported_authentication_policy", "The configured sign-in policy is not supported.");
                    return;
            }
            await next(context);
        }

        private static Task DenyAsync(HttpContext context, string code, string detail) =>
            Results.Problem(statusCode: StatusCodes.Status403Forbidden, detail: detail, instance: context.Request.Path,
                extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
    }
}
