// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Services.DatabaseIntegrity;
using Cotton.Server.Services.Passkeys;
using EasyExtensions.Passkeys;
using EasyExtensions.Passkeys.Models;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using EasyExtensions.Mediator;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Auth.Passkeys
{
    public record BeginPasskeySignInRequest(string? Username = null, Guid? PendingUserId = null)
        : IRequest<ActionResult<PasskeyAssertionOptionsResponseDto>>;

    public class BeginPasskeySignInRequestHandler(
        CottonDbContext _dbContext,
        IMemoryCache _cache,
        IPasskeyServerFactory _factory,
        IDatabaseIntegrityVerifier _integrity)
        : IRequestHandler<BeginPasskeySignInRequest, ActionResult<PasskeyAssertionOptionsResponseDto>>
    {
        public async Task<ActionResult<PasskeyAssertionOptionsResponseDto>> Handle(BeginPasskeySignInRequest command, CancellationToken ct)
        {
            Guid? scopedUserId = command.PendingUserId;
            CredentialDescriptor[] allowedCredentials = [];

            string? normalizedUsername = command.Username?.Trim();
            if (scopedUserId is null && !string.IsNullOrEmpty(normalizedUsername))
            {
                User? user = await _dbContext.Users
                    .FirstOrDefaultAsync(x => x.Username == normalizedUsername || x.Email == normalizedUsername, ct);

                if (user is not null)
                {
                    _integrity.RequireValid(_dbContext, user, "passkey.assertion-options");
                    scopedUserId = user.Id;
                }
            }

            if (scopedUserId is Guid userId)
            {
                var userCredentials = await _dbContext.UserPasskeyCredentials
                    .AsNoTracking()
                    .Where(x => x.UserId == userId)
                    .Select(x => new { x.CredentialId, x.Transports })
                    .ToListAsync(ct);
                if (command.PendingUserId is not null && userCredentials.Count == 0)
                {
                    return FactorEnrollmentConflict.FactorsChanged();
                }
                allowedCredentials = userCredentials
                    .Select(x => PasskeyProtocolMapper.CreateCredentialDescriptor(x.CredentialId, x.Transports))
                    .ToArray();
            }

            IPasskeyServer server = await _factory.CreateAsync(ct);
            AuthenticationOptions options = server.CreateAuthenticationOptions(allowedCredentials);

            string requestId = PasskeyChallenges.CreateRequestId();
            _cache.Set(PasskeyChallenges.AssertionCacheKey(requestId), new PasskeyAssertionState(scopedUserId, options), PasskeyChallenges.OptionsLifetime);

            return new PasskeyAssertionOptionsResponseDto
            {
                RequestId = requestId,
                Options = JsonSerializer.Deserialize<JsonElement>(PasskeyJson.Serialize(options))
            };
        }
    }
}
