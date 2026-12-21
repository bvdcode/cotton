// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions;
using Microsoft.AspNetCore.Mvc.Filters;
using Cotton.Server.Models.Results;
using System.IdentityModel.Tokens.Jwt;

namespace Cotton.Server.Auth
{
    [AttributeUsage(AttributeTargets.Method)]
    public class RequireFactorProofAttribute(bool allowFirstEnrollment = false) : Attribute, IAsyncActionFilter
    {
        internal static ApiProblemResult ProofRequired() =>
            new(StatusCodes.Status403Forbidden, "Sign in again with an authenticator or passkey.", "recent_factor_required");

        internal static bool IsFirstEnrollment(HttpContext context) =>
            context.Items.ContainsKey(typeof(RequireFactorProofAttribute));

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            HttpContext http = context.HttpContext;
            Guid userId = http.User.GetUserId();
            IServiceProvider services = http.RequestServices;
            RecentFactorProof proof = services.GetRequiredService<RecentFactorProof>();
            if (!proof.Has(userId, http.User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value))
            {
                if (!allowFirstEnrollment || await services.GetRequiredService<TwoFactorEnrollmentCache>().IsConfiguredAsync(userId,
                    services.GetRequiredService<CottonDbContext>(), services.GetRequiredService<IDatabaseIntegrityVerifier>(), http.RequestAborted))
                {
                    context.Result = ProofRequired();
                    return;
                }
                http.Items[typeof(RequireFactorProofAttribute)] = true;
            }
            await next();
        }
    }
}
