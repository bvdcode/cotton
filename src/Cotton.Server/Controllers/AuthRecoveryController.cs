// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Handlers.Auth.Recovery;
using Cotton.Server.Handlers.Users;
using Cotton.Server.Models.Dto;
using Microsoft.AspNetCore.Authorization;
using System.IdentityModel.Tokens.Jwt;
using Cotton.Server.Models.Requests;
using EasyExtensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Route(Routes.V1.Auth)]
    public class AuthRecoveryController(IMediator _mediator) : ControllerBase
    {
        [Authorize]
        [EnableRateLimiting(AuthRateLimitPolicies.PasswordVerification)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [HttpPost("recovery-codes")]
        public Task<ActionResult<string[]>> ReplaceCodes(CancellationToken ct) =>
            _mediator.Send(new ReplaceRecoveryCodesRequest(User.GetUserId(), User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value), ct);

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [HttpPost("recovery-codes/setup")]
        public Task<ActionResult<FactorRecoverySetup>> BeginRecovery(FactorRecoveryCredentials credentials, CancellationToken ct) =>
            _mediator.Send(new BeginFactorRecoveryRequest(credentials, Request.Host.Host), ct);

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [HttpPost("recovery-codes/confirm")]
        public Task<ActionResult> FinishRecovery(FinishFactorRecoveryRequest request, CancellationToken ct) =>
            _mediator.Send(request, ct);

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword(
            [FromBody] ForgotPasswordRequestDto request,
            CancellationToken cancellationToken)
        {
            SendPasswordResetRequest command = new(request.UsernameOrEmail, Request);
            await _mediator.Send(command, cancellationToken);
            return Ok();
        }

        [EnableRateLimiting(AuthRateLimitPolicies.Interactive)]
        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword(
            [FromBody] ResetPasswordRequestDto request,
            CancellationToken cancellationToken)
        {
            ConfirmPasswordResetRequest command = new(request.Token, request.NewPassword);
            await _mediator.Send(command, cancellationToken);
            return Ok();
        }
    }
}
