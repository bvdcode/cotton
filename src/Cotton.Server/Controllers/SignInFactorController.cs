// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Auth;
using Cotton.Server.Handlers.Auth.Passkeys;
using Cotton.Server.Handlers.Auth.Recovery;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;
using EasyExtensions.AspNetCore.Exceptions;

using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Route(Routes.V1.Auth + "/login/factor")]
    public class SignInFactorController(SignInFactorChallenge challenge, IMediator mediator) : ControllerBase
    {
        [HttpGet]
        public Task<SignInFactorsDto> Get(CancellationToken ct) => mediator.Send(new GetSignInFactorsQuery(), ct);

        [HttpPost("totp/setup")]
        public async Task<TotpSetup> Setup(CancellationToken ct)
        {
            User user = await GetUnenrolledUserAsync(ct);
            TotpOperationResult result = await mediator.Send(new SetupTotpRequest(user.Id, Request.Host.Host), ct);
            return result.Setup ?? throw new BadRequestException(result.Error!);
        }

        [HttpPost("totp/verify")]
        public Task<ActionResult<AuthSessionResponseDto>> Verify(ConfirmTotpRequestDto request, CancellationToken ct) =>
            mediator.Send(new CompleteFactorSignInRequest(request.TwoFactorCode, Request.GetTrustedClientIPAddress(), Request.Headers.UserAgent.ToString()), ct);

        [HttpPost("passkey/setup")]
        public async Task<PasskeyRegistrationOptionsResponseDto> BeginRegistration(CancellationToken ct)
        {
            User user = await GetUnenrolledUserAsync(ct);
            return await mediator.Send(new BeginPasskeyRegistrationRequest(user.Id, null), ct);
        }

        [HttpPost("passkey/register")]
        public Task<AuthSessionResponseDto> Register(FinishPasskeyRegistrationRequestDto request, CancellationToken ct) =>
            mediator.Send(new CompleteFirstPasskeySignInRequest(request), ct);

        [HttpPost("passkey/options")]
        public async Task<PasskeyAssertionOptionsResponseDto> BeginAssertion(CancellationToken ct)
        {
            (_, User user) = await challenge.ReadAsync(ct);
            return await mediator.Send(new BeginPasskeySignInRequest(user.Username), ct);
        }

        [HttpPost("passkey/verify")]
        public Task<ActionResult<AuthSessionResponseDto>> VerifyAssertion(FinishPasskeyAssertionRequestDto credential, CancellationToken ct) =>
            mediator.Send(new FinishPasskeySignInRequest(credential, CompletePendingSignIn: true), ct);

        [HttpDelete]
        public async Task<IActionResult> Cancel(CancellationToken ct)
        {
            await challenge.CancelAsync(ct);
            return NoContent();
        }

        [HttpPost("recover")]
        public async Task<ActionResult<FactorRecoverySetup>> Recover([FromBody] string recoveryCode, CancellationToken ct)
        {
            (_, User user) = await challenge.ReadAsync(ct);
            return await mediator.Send(new PrepareFactorRecoveryRequest(user, recoveryCode, Request.Host.Host), ct);
        }

        private async Task<User> GetUnenrolledUserAsync(CancellationToken ct)
        {
            SignInFactorsDto factors = await mediator.Send(new GetSignInFactorsQuery(), ct);
            if (factors.HasPasskey || factors.HasTotp)
            {
                throw new BadRequestException("Use an existing sign-in factor.");
            }
            (_, User user) = await challenge.ReadAsync(ct);
            return user;
        }
    }
}
