// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models.Enums;
using Cotton.Server.Auth;
using Cotton.Server.Handlers.Settings;
using Cotton.Server.Models.Dto;
using Cotton.Server.Providers;
using Cotton.Server.Services.Passkeys;
using EasyExtensions;
using EasyExtensions.Mediator;
using EasyExtensions.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Controllers
{
    [ApiController]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [Route(Routes.V1.Settings + "/authentication-policy")]
    public class AuthenticationPolicyController(
        SettingsProvider settings,
        InstanceAuthenticationPolicy policy,
        HardwarePasskeyPolicy hardware,
        IMediator mediator) : SettingsControllerBase(settings)
    {
        [HttpGet]
        public async Task<AuthenticationPolicyDto> Get(CancellationToken cancellationToken)
        {
            return new(await policy.GetAsync(cancellationToken), hardware.IsConfigured);
        }

        [HttpPatch]
        public async Task<IActionResult> Set([FromBody] AuthenticationPolicy mode, CancellationToken cancellationToken)
        {
            await mediator.Send(new UpdateAuthenticationPolicyRequest(User.GetUserId(), mode, GetFallbackPublicBaseUrl()), cancellationToken);
            return NoContent();
        }
    }
}
