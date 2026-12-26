// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Handlers.Auth.Passkeys;
using Cotton.Server.Models.Dto;
using EasyExtensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.IdentityModel.Tokens.Jwt;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Route(Routes.V1.Auth)]
    public class AuthPasskeyController(IMediator mediator) : ControllerBase
    {
        [Authorize]
        [SkipTwoFactorRequirement]
        [HttpGet("passkeys")]
        public async Task<IActionResult> Get(CancellationToken cancellationToken)
        {
            return Ok(await mediator.Send(new GetPasskeysQuery(User.GetUserId()), cancellationToken));
        }

        [Authorize]
        [SkipTwoFactorRequirement]
        [RequireFactorProof(allowFirstEnrollment: true)]
        [HttpPost("passkeys/registration/options")]
        public async Task<IActionResult> BeginRegistration(
            [FromBody] BeginPasskeyRegistrationRequestDto request, CancellationToken cancellationToken)
        {
            return Ok(await mediator.Send(new BeginPasskeyRegistrationRequest(User.GetUserId(), request.Label), cancellationToken));
        }

        [Authorize]
        [SkipTwoFactorRequirement]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [RequireFactorProof(allowFirstEnrollment: true)]
        [HttpPost("passkeys/registration/verify")]
        public Task<ActionResult<PasskeyCredentialDto>> FinishRegistration(
            [FromBody] FinishPasskeyRegistrationRequestDto request, CancellationToken cancellationToken)
        {
            return mediator.Send(new FinishPasskeyRegistrationRequest(User.GetUserId(), request,
                FirstFactorOnly: RequireFactorProofAttribute.IsFirstEnrollment(HttpContext),
                SessionId: User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value), cancellationToken);
        }

        [Authorize]
        [HttpPut("passkeys/{credentialId:guid}")]
        public async Task<IActionResult> Rename(
            [FromRoute] Guid credentialId, [FromBody] RenamePasskeyRequestDto request, CancellationToken cancellationToken)
        {
            return Ok(await mediator.Send(new RenamePasskeyRequest(User.GetUserId(), credentialId, request.Label), cancellationToken));
        }

        [Authorize]
        [RequireFactorProof]
        [HttpDelete("passkeys/{credentialId:guid}")]
        public Task<ActionResult> Delete([FromRoute] Guid credentialId, CancellationToken cancellationToken) =>
            mediator.Send(new DeletePasskeyRequest(User.GetUserId(), credentialId, User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value), cancellationToken);

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [HttpPost("passkeys/assertion/options")]
        public Task<ActionResult<PasskeyAssertionOptionsResponseDto>> BeginAssertion(
            [FromBody] BeginPasskeyAssertionRequestDto request, CancellationToken cancellationToken) =>
            mediator.Send(new BeginPasskeySignInRequest(request.Username), cancellationToken);

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [HttpPost("passkeys/assertion/verify")]
        public Task<ActionResult<AuthSessionResponseDto>> FinishAssertion(
            [FromBody] FinishPasskeyAssertionRequestDto request, CancellationToken cancellationToken)
        {
            return mediator.Send(new FinishPasskeySignInRequest(request), cancellationToken);
        }
    }
}
