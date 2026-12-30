// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Abstractions;
using Cotton.Server.Services;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public class LayoutMutationGateProbe : ILayoutMutationGate
    {
        private readonly LayoutMutationGate _gate = new();
        private readonly TaskCompletionSource<Guid> _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Guid> FirstBlockedLayout => _blocked.Task;

        public Task<IAsyncDisposable> EnterAsync(Guid layoutId, CancellationToken cancellationToken)
        {
            Task<IAsyncDisposable> entry = _gate.EnterAsync(layoutId, cancellationToken);
            if (!entry.IsCompleted)
            {
                _blocked.TrySetResult(layoutId);
            }
            return entry;
        }
    }
}
