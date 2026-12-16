// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Results;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Mvc;
using System.Net;

namespace Cotton.Server.Handlers.Auth
{
    public record CompleteFactorSignInRequest(string Code, IPAddress Address, string UserAgent) : IRequest<ActionResult<AuthSessionResponseDto>>;

    public class CompleteFactorSignInRequestHandler(SignInFactorChallenge challenge, IMediator mediator, AuthSessionIssuer issuer)
        : IRequestHandler<CompleteFactorSignInRequest, ActionResult<AuthSessionResponseDto>>
    {
        public async Task<ActionResult<AuthSessionResponseDto>> Handle(CompleteFactorSignInRequest request, CancellationToken ct)
        {
            await using IAsyncDisposable? lease = await challenge.EnterCompletionAsync(ct);
            if (await challenge.TryReadAsync(ct) is not { } active)
            {
                return new ApiProblemResult(StatusCodes.Status400BadRequest, SignInFactorChallenge.ExpiredMessage, "sign_in_factor_expired");
            }
            (PendingFactorSignIn pending, User user) = active;
            string[]? codes = null;
            if (user.IsTotpEnabled)
            {
                string? error = await mediator.Send(new ValidateLoginTotpRequest(user, request.Code, request.Address, request.UserAgent), ct);
                if (error is not null)
                {
                    return new ApiProblemResult(403, error, "invalid_totp");
                }
            }
            else
            {
                TotpOperationResult result = await mediator.Send(new ConfirmTotpRequest(user.Id, request.Code,
                    request.Address, request.UserAgent, FirstFactorOnly: true), ct);
                if (result.Status != TotpOperationStatus.Success)
                {
                    return new ApiProblemResult(403, result.Error!, "invalid_totp");
                }
                codes = result.RecoveryCodes;
            }

            challenge.Finish();
            AuthSessionResponseDto session = await issuer.SignInAsync(user, pending.TrustDevice, AuthType.TimeBasedOneTimePassword, ct);
            session.RecoveryCodes = codes;
            return session;
        }
    }
}
