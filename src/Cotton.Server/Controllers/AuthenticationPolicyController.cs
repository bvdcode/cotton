// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Handlers.Settings;
using Cotton.Server.Models;
using Cotton.Server.Providers;
using Cotton.Server.Services;
using EasyExtensions.Mediator;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [Route(Routes.V1.Settings + "/authentication-policy")]
    public class AuthenticationPolicyController(SettingsProvider settings, IMediator mediator) : SettingsControllerBase(settings)
    {
        [HttpPatch("require-two-factor")]
        public async Task<IActionResult> SetTwoFactorRequirement(
            [FromBody] bool enabled, CancellationToken cancellationToken)
        {
            return await mediator.Send(new SetTwoFactorRequirementCommand(
                enabled, User.FindFirstValue(AuthSessionIssuer.AuthenticationMethodClaim), GetFallbackPublicBaseUrl()), cancellationToken);
        }
    }
}
