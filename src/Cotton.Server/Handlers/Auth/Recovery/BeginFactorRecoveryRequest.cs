// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Models.Requests;
using Cotton.Server.Models.Results;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Abstractions;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.Auth.Recovery
{
    public record BeginFactorRecoveryRequest(FactorRecoveryCredentials Credentials, string Host) : IRequest<ActionResult<FactorRecoverySetup>>;

    public class BeginFactorRecoveryRequestHandler(CottonDbContext db, IMediator mediator,
        IDatabaseIntegrityVerifier integrity, IPasswordHashService hasher)
        : IRequestHandler<BeginFactorRecoveryRequest, ActionResult<FactorRecoverySetup>>
    {
        public async Task<ActionResult<FactorRecoverySetup>> Handle(BeginFactorRecoveryRequest request, CancellationToken ct)
        {
            string login = request.Credentials.Username.Trim();
            List<User> matches = await db.Users
                .Where(item => item.Username == login || item.Email == login)
                .Take(2)
                .ToListAsync(ct);
            if (matches.Count != 1)
            {
                return InvalidProof();
            }
            User user = matches[0];
            integrity.RequireValid(db, user, "auth.factor-recovery");
            if (string.IsNullOrEmpty(user.PasswordPhc) || !hasher.Verify(request.Credentials.Password, user.PasswordPhc))
            {
                return InvalidProof();
            }

            return await mediator.Send(new PrepareFactorRecoveryRequest(user, request.Credentials.RecoveryCode, request.Host), ct);
        }

        private static ApiProblemResult InvalidProof() => new(403, "Invalid sign-in details or recovery code.", "invalid_recovery_proof");
    }
}
