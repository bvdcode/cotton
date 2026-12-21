// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Handlers.Auth;
using Cotton.Server.Models.Requests;
using EasyExtensions;
using EasyExtensions.AspNetCore.Authorization.Abstractions;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.IdentityModel.Tokens.Jwt;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Authorize]
    [Route(Routes.V1.Auth)]
    public class AuthTotpController(IMediator _mediator) : ControllerBase
    {
        [EnableRateLimiting(AuthRateLimitPolicies.PasswordVerification)]
        [HttpPost("totp/verify")]
        public async Task<IActionResult> Verify(
            [FromBody] ConfirmTotpRequestDto request,
            CancellationToken cancellationToken)
        {
            VerifySessionTotpRequest command = new(
                User.GetUserId(),
                User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value,
                request.TwoFactorCode,
                Request.GetTrustedClientIPAddress(),
                Request.Headers.UserAgent.ToString());
            return await _mediator.Send(command, cancellationToken);
        }

        [EnableRateLimiting(AuthRateLimitPolicies.PasswordVerification)]
        [RequireFactorProof]
        [HttpDelete("totp/disable")]
        public async Task<IActionResult> Disable(
            [FromBody] DisableTotpRequestDto request,
            CancellationToken cancellationToken)
        {
            DisableTotpRequest command = new(
                User.GetUserId(),
                User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value,
                request.Password,
                Request.GetTrustedClientIPAddress(),
                Request.Headers.UserAgent.ToString());
            TotpOperationResult result = await _mediator.Send(command, cancellationToken);
            return ToActionResult(result);
        }

        [SkipTwoFactorRequirement]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [RequireFactorProof(allowFirstEnrollment: true)]
        [HttpPost("totp/confirm")]
        public async Task<IActionResult> Confirm(
            [FromBody] ConfirmTotpRequestDto request,
            CancellationToken cancellationToken)
        {
            ConfirmTotpRequest command = new(
                TotpEnrollment.ForSession(User),
                request.TwoFactorCode,
                Request.GetTrustedClientIPAddress(),
                Request.Headers.UserAgent.ToString(),
                FirstFactorOnly: RequireFactorProofAttribute.IsFirstEnrollment(HttpContext),
                SessionId: User.FindFirst(JwtRegisteredClaimNames.Sid)?.Value);
            TotpOperationResult result = await _mediator.Send(command, cancellationToken);
            if (result.Status == TotpOperationStatus.Conflict)
            {
                return FactorEnrollmentConflict.FactorsChanged();
            }
            return ToActionResult(result);
        }

        [SkipTwoFactorRequirement]
        [RequireFactorProof(allowFirstEnrollment: true)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [HttpPost("totp/setup")]
        public async Task<IActionResult> Setup(CancellationToken cancellationToken)
        {
            SetupTotpRequest command = new(TotpEnrollment.ForSession(User), Request.Host.Host);
            TotpOperationResult result = await _mediator.Send(command, cancellationToken);
            return ToActionResult(result);
        }

        private IActionResult ToActionResult(TotpOperationResult result)
        {
            return result.Status switch
            {
                TotpOperationStatus.Success when result.Setup is not null => Ok(result.Setup),
                TotpOperationStatus.Success when result.RecoveryCodes is not null => Ok(result.RecoveryCodes),
                TotpOperationStatus.Success => Ok(),
                TotpOperationStatus.BadRequest => this.ApiBadRequest(result.Error!),
                TotpOperationStatus.Unauthorized => this.ApiUnauthorized(result.Error!),
                TotpOperationStatus.Forbidden => this.ApiForbidden(result.Error!),
                TotpOperationStatus.RecentFactorRequired => RequireFactorProofAttribute.ProofRequired(),
                TotpOperationStatus.Conflict => this.ApiConflict(result.Error!),
                _ => throw new InvalidOperationException($"Unsupported TOTP operation status: {result.Status}"),
            };
        }
    }
}
