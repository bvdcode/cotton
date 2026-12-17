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
using Microsoft.Extensions.Caching.Memory;
using System.Net;

namespace Cotton.Server.Handlers.Auth
{
    public record CompleteFactorSignInRequest(string Code, IPAddress Address, string UserAgent) : IRequest<ActionResult<AuthSessionResponseDto>>;

    public class CompleteFactorSignInRequestHandler(SignInFactorChallenge challenge, IMediator mediator, AuthSessionIssuer issuer,
        IMemoryCache cache)
        : IRequestHandler<CompleteFactorSignInRequest, ActionResult<AuthSessionResponseDto>>
    {
        public async Task<ActionResult<AuthSessionResponseDto>> Handle(CompleteFactorSignInRequest request, CancellationToken ct)
        {
            await using IAsyncDisposable? lease = await challenge.EnterCompletionAsync(ct);
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            string[]? codes = null;
            TotpEnrollment enrollment = TotpEnrollment.ForSignIn(user.Id, pending.AttemptId);
            if (user.IsTotpEnabled && enrollment.Read(cache) is null)
            {
                ApiProblemResult? error = await mediator.Send(new ValidateLoginTotpRequest(user, request.Code, request.Address, request.UserAgent), ct);
                if (error is not null)
                {
                    return error;
                }
            }
            else
            {
                TotpOperationResult result = await mediator.Send(new ConfirmTotpRequest(enrollment, request.Code,
                    request.Address, request.UserAgent, FirstFactorOnly: true), ct);
                switch (result.Status)
                {
                    case TotpOperationStatus.Success:
                        codes = result.RecoveryCodes;
                        break;
                    case TotpOperationStatus.Conflict:
                        return FactorEnrollmentConflict.FactorsChanged();
                    case TotpOperationStatus.Forbidden:
                        return new ApiProblemResult(StatusCodes.Status403Forbidden, result.Error!, "invalid_totp");
                    case TotpOperationStatus.BadRequest:
                        return new ApiProblemResult(StatusCodes.Status400BadRequest, result.Error!, "totp_setup_required");
                    case TotpOperationStatus.Unauthorized:
                        throw new SignInFactorExpiredException();
                    default:
                        throw new InvalidOperationException($"Unsupported TOTP operation status: {result.Status}");
                }
            }

            challenge.Finish();
            AuthSessionResponseDto session = await issuer.SignInAsync(user, pending.TrustDevice, AuthType.TimeBasedOneTimePassword, ct);
            session.RecoveryCodes = codes;
            return session;
        }
    }
}
