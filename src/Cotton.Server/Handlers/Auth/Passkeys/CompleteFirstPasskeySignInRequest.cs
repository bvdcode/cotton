// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record CompleteFirstPasskeySignInRequest(FinishPasskeyRegistrationRequestDto Credential) : IRequest<ActionResult<AuthSessionResponseDto>>;

    public class CompleteFirstPasskeySignInRequestHandler(SignInFactorChallenge challenge, IMediator mediator, AuthSessionIssuer issuer)
        : IRequestHandler<CompleteFirstPasskeySignInRequest, ActionResult<AuthSessionResponseDto>>
    {
        public async Task<ActionResult<AuthSessionResponseDto>> Handle(CompleteFirstPasskeySignInRequest request, CancellationToken ct)
        {
            await using IAsyncDisposable? lease = await challenge.EnterCompletionAsync(ct);
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            ActionResult<PasskeyCredentialDto> key = await mediator.Send(
                new FinishPasskeyRegistrationRequest(user.Id, request.Credential, FirstFactorOnly: true), ct);
            if (key.Result is not null)
            {
                return key.Result;
            }
            challenge.Finish();
            AuthSessionResponseDto session = await issuer.SignInAsync(user, pending.TrustDevice, AuthType.Passkey, ct, key.Value!.Id);
            session.RecoveryCodes = key.Value.RecoveryCodes;
            return session;
        }
    }
}
