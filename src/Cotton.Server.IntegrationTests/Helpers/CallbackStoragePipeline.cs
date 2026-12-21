// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Storage.Pipelines;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public class CallbackStoragePipeline(
        IStoragePipeline inner, Func<int, CancellationToken, Task> beforeRead, Func<int, Task>? beforeWrite = null) : IStoragePipeline
    {
        public CallbackStoragePipeline(IStoragePipeline inner, Func<int, Task> beforeRead, Func<int, Task>? beforeWrite = null)
            : this(inner, (attempt, _) => beforeRead(attempt), beforeWrite)
        {
        }

        public int ReadCount { get; private set; }

        public int WriteCount { get; private set; }

        public async Task<Stream> ReadAsync(string uid, PipelineContext? context = null, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            await beforeRead(ReadCount, cancellationToken);
            return await inner.ReadAsync(uid, context, cancellationToken);
        }

        public Task<bool> DeleteAsync(string uid, CancellationToken cancellationToken = default) => inner.DeleteAsync(uid);

        public Task<bool> ExistsAsync(string uid, CancellationToken cancellationToken = default) => inner.ExistsAsync(uid);

        public Task<long> GetSizeAsync(string uid, CancellationToken cancellationToken = default) => inner.GetSizeAsync(uid);

        public async Task<long> WriteAsync(string uid, Stream stream, PipelineContext? context = null,
            CancellationToken cancellationToken = default)
        {
            WriteCount++;
            if (beforeWrite is not null)
            {
                await beforeWrite(WriteCount);
            }
            return await inner.WriteAsync(uid, stream, context, cancellationToken);
        }

        public IAsyncEnumerable<string> ListAllKeysAsync(CancellationToken ct = default) => inner.ListAllKeysAsync(ct);

        public IAsyncEnumerable<string> ListKeysByPrefixAsync(char prefix, CancellationToken ct = default) =>
            inner.ListKeysByPrefixAsync(prefix, ct);
    }
}
