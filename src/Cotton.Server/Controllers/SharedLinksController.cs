// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Handlers.Sharing;
using Cotton.Server.Models.Enums;
using EasyExtensions;
using EasyExtensions.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cotton.Server.Controllers
{
    [ApiController, Authorize, Route(Routes.V1.Base + "/share-links")]
    public class SharedLinksController(IMediator mediator) : ControllerBase
    {
        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> List([FromQuery] bool includeExpired, CancellationToken ct)
            => Ok(await mediator.Send(new ListSharedLinksQuery(User.GetUserId(), includeExpired), ct));

        [HttpPost("{kind}/{id:guid}/revoke")]
        public async Task<IActionResult> Revoke(SharedLinkKind kind, Guid id, CancellationToken ct)
        {
            bool revoked = await mediator.Send(new RevokeSharedLinkRequest(User.GetUserId(), kind, id), ct);
            return revoked ? NoContent() : NotFound();
        }
    }
}
