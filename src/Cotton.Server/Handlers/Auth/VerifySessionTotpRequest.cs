// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Auth;
using Cotton.Server.Models.Results;
using Cotton.Server.Services;
using Cotton.Server.Services.DatabaseIntegrity;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;
using Microsoft.AspNetCore.Mvc;
using System.Net;

namespace Cotton.Server.Handlers.Auth
{
    public record VerifySessionTotpRequest(Guid UserId, string? SessionId, string TwoFactorCode,
        IPAddress ClientIpAddress, string UserAgent) : IRequest<ActionResult>;

    public class VerifySessionTotpRequestHandler(CottonDbContext db, IDatabaseIntegrityVerifier integrity,
        IMediator mediator, RecentFactorProof proof, UserFactors factors) : IRequestHandler<VerifySessionTotpRequest, ActionResult>
    {
        public async Task<ActionResult> Handle(VerifySessionTotpRequest request, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId))
            {
                return RequireFactorProofAttribute.ProofRequired();
            }

            await using IAsyncDisposable lease = await factors.EnterAsync(request.UserId, ct);
            User? user = await UserFactors.LoadCurrentUserAsync(db, request.UserId, ct);
            if (user is null || !user.IsTotpEnabled)
            {
                return FactorEnrollmentConflict.FactorsChanged();
            }

            integrity.RequireValid(db, user, "auth.verify-session-totp");
            ApiProblemResult? error = await mediator.Send(new ValidateLoginTotpRequest(
                user, request.TwoFactorCode, request.ClientIpAddress, request.UserAgent), ct);
            if (error is not null)
            {
                return error;
            }

            await db.SaveChangesAsync(ct);
            proof.Prepare(user.Id, request.SessionId)();
            return new NoContentResult();
        }
    }
}
