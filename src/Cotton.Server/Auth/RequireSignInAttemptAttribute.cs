// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Server.Models.Results;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Cotton.Server.Auth
{
    [AttributeUsage(AttributeTargets.Class)]
    public class RequireSignInAttemptAttribute : Attribute, IAuthorizationFilter, IExceptionFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            SignInFactorChallenge challenge = context.HttpContext.RequestServices.GetRequiredService<SignInFactorChallenge>();
            if (challenge.GetCurrentAttempt() is null)
            {
                context.Result = Expired();
            }
        }

        public void OnException(ExceptionContext context)
        {
            if (context.Exception is SignInFactorExpiredException)
            {
                context.Result = Expired();
                context.ExceptionHandled = true;
            }
        }

        private static ApiProblemResult Expired() =>
            new(StatusCodes.Status400BadRequest, SignInFactorExpiredException.Detail, "sign_in_factor_expired");
    }
}
