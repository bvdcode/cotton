// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using EasyExtensions.Models.Enums;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record CompleteFirstPasskeySignInRequest(FinishPasskeyRegistrationRequestDto Credential) : IRequest<AuthSessionResponseDto>;

    public class CompleteFirstPasskeySignInRequestHandler(SignInFactorChallenge challenge, IMediator mediator, AuthSessionIssuer issuer)
        : IRequestHandler<CompleteFirstPasskeySignInRequest, AuthSessionResponseDto>
    {
        public async Task<AuthSessionResponseDto> Handle(CompleteFirstPasskeySignInRequest request, CancellationToken ct)
        {
            await using IAsyncDisposable? lease = await challenge.EnterCompletionAsync(ct);
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            PasskeyCredentialDto key = await mediator.Send(new FinishPasskeyRegistrationRequest(user.Id, request.Credential, FirstFactorOnly: true), ct);
            challenge.Finish();
            AuthSessionResponseDto session = await issuer.SignInAsync(user, pending.TrustDevice, AuthType.Passkey, ct);
            session.RecoveryCodes = key.RecoveryCodes;
            return session;
        }
    }
}
