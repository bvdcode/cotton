// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Auth;
using Cotton.Sdk.Auth;

namespace Cotton.Sdk.Tests.Fakes
{
    internal class ObservingTokenStore : ICottonTokenStore
    {
        private TokenPairDto? _tokens;

        public bool SaveCompleted { get; private set; }

        public bool FailSave { get; set; }

        public void ResetSaveObservation()
        {
            SaveCompleted = false;
        }

        public Task<TokenPairDto?> GetAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_tokens is null
                ? null
                : new TokenPairDto
                {
                    AccessToken = _tokens.AccessToken,
                    RefreshToken = _tokens.RefreshToken,
                });
        }

        public Task SaveAsync(TokenPairDto tokens, CancellationToken cancellationToken = default)
        {
            if (FailSave)
            {
                throw new IOException("Token persistence failed.");
            }

            _tokens = new TokenPairDto
            {
                AccessToken = tokens.AccessToken,
                RefreshToken = tokens.RefreshToken,
            };
            SaveCompleted = true;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _tokens = null;
            return Task.CompletedTask;
        }
    }
}
