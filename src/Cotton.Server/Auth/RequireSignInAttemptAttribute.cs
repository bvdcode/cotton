// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Results;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Cotton.Server.Auth
{
    [AttributeUsage(AttributeTargets.Class)]
    public class RequireSignInAttemptAttribute : Attribute, IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            SignInFactorChallenge challenge = context.HttpContext.RequestServices.GetRequiredService<SignInFactorChallenge>();
            if (challenge.GetCurrentAttempt() is null)
            {
                context.Result = new ApiProblemResult(StatusCodes.Status400BadRequest,
                    SignInFactorChallenge.ExpiredMessage, "sign_in_factor_expired");
            }
        }
    }
}
