// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Handlers.Settings;
using Cotton.Server.Models;
using Cotton.Server.Models.Requests;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using EasyExtensions;
using EasyExtensions.Mediator;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [Route(Routes.V1.Settings + "/authentication-policy")]
    public class AuthenticationPolicyController(SettingsProvider settings, IMediator mediator) : SettingsControllerBase(settings)
    {
        [HttpPatch("require-two-factor")]
        public async Task<IActionResult> SetTwoFactorRequirement(
            TwoFactorRequirementRequest request, CancellationToken cancellationToken)
        {
            return await mediator.Send(new SetTwoFactorRequirementCommand(
                request.Enabled, request.ExemptOpenIdFromTwoFactor,
                User.GetUserId(), User.FindFirstValue(JwtRegisteredClaimNames.Sid),
                AuthSessionIssuer.HasOpenIdAuthentication(User), GetFallbackPublicBaseUrl()), cancellationToken);
        }
    }
}
