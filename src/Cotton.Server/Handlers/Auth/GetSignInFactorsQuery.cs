// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Dto;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Auth
{
    public record GetSignInFactorsQuery : IRequest<SignInFactorsDto>;

    public class GetSignInFactorsQueryHandler(SignInFactorChallenge challenge, CottonDbContext db)
        : IRequestHandler<GetSignInFactorsQuery, SignInFactorsDto>
    {
        public async Task<SignInFactorsDto> Handle(GetSignInFactorsQuery query, CancellationToken ct)
        {
            (PendingFactorSignIn pending, User user) = await challenge.ReadAsync(ct);
            bool hasKey = await db.UserPasskeyCredentials.AnyAsync(key => key.UserId == user.Id, ct);
            return new SignInFactorsDto(user.Username, pending.ReturnUrl, user.IsTotpEnabled, hasKey);
        }
    }
}
