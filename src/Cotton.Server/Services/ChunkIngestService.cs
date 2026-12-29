// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Jobs;
using Cotton.Server.Logging;
using Cotton.Server.Providers;
using Cotton.Storage.Abstractions;
using Cotton.Storage.Pipelines;
using Cotton.Storage.Processors;
using Cotton.Topology.Abstractions;
using EasyExtensions.AspNetCore.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Security.Cryptography;

namespace Cotton.Server.Services
{
    public class ChunkIngestService(
        CottonDbContext _dbContext,
        ILayoutService _layouts,
        IStoragePipeline _storage,
        StoragePressureGuard _storagePressure,
        SettingsProvider _settingsProvider,
        ILogger<ChunkIngestService> _logger)
        : IChunkIngestService
    {
        private const int GcWaitStepMs = 100;
        private const int GcWaitMaxMs = 30_000;

        /// <summary>
        /// Stores a chunk if it does not already exist and records ownership.
        /// </summary>
        public async Task<Chunk> UpsertChunkAsync(Guid userId, byte[] buffer, int length, CancellationToken ct = default)
        {
            byte[] chunkHash = SHA256.HashData(buffer.AsSpan(0, length));
            return await UpsertChunkAsync(userId, buffer, length, chunkHash, ct);
        }

        private async Task<Chunk> UpsertChunkAsync(Guid userId, byte[] buffer, int length, byte[] chunkHash, CancellationToken ct)
        {
            return await UpsertChunkCoreAsync(
                userId,
                length,
                chunkHash,
                async (storageKey, existsInStorage, cancellationToken) =>
                {
                    if (!existsInStorage)
                    {
                        return await WriteChunkAsync(
                            storageKey,
                            buffer,
                            length,
                            cancellationToken);
                    }

                    return null;
                },
                ct);
        }

        private async Task<Chunk> UpsertChunkCoreAsync(
            Guid userId,
            int length,
            byte[] chunkHash,
            Func<string, bool, CancellationToken, Task<long?>> prepareContentAsync,
            CancellationToken ct)
        {
            string storageKey = Hasher.ToHexStringHash(chunkHash);
            await WaitForGarbageCollectionAsync(storageKey, ct);

            ServerSettingsSnapshot settings = _settingsProvider.GetServerSettings();
            Chunk? chunk = await _layouts.FindChunkAsync(chunkHash, ct);
            bool existsInStorage = await _storage.ExistsAsync(storageKey);

            long? writtenSizeBytes = await prepareContentAsync(
                storageKey,
                existsInStorage,
                ct);

            Chunk? reusedChunk = await TryReuseDeduplicatedChunkAsync(
                chunk,
                settings.AllowCrossUserDeduplication,
                existsInStorage,
                storageKey,
                chunkHash,
                length,
                userId,
                ct);
            if (reusedChunk is not null)
            {
                return reusedChunk;
            }

            long storedSizeBytes = writtenSizeBytes
                ?? await _storage.GetSizeAsync(storageKey);
            chunk = await UpsertChunkMetadataAsync(chunk, chunkHash, length, storedSizeBytes, ct);

            await EnsureOwnershipAsync(chunkHash, userId, ct);
            return await SaveChunkUpsertAsync(chunk, chunkHash, storageKey, userId, ct);
        }

        /// <summary>
        /// Records ownership for an already stored cross-user deduplicated chunk.
        /// </summary>
        public async Task<Chunk> ReuseExistingChunkAsync(Guid userId, byte[] chunkHash, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(chunkHash);
            if (chunkHash.Length != SHA256.HashSizeInBytes)
            {
                throw new ArgumentException("Chunk hash must be a SHA-256 digest.", nameof(chunkHash));
            }

            ServerSettingsSnapshot settings = _settingsProvider.GetServerSettings();
            if (!settings.AllowCrossUserDeduplication)
            {
                throw new EntityNotFoundException(nameof(Chunk), "Chunk is not available for reuse.");
            }

            string storageKey = Hasher.ToHexStringHash(chunkHash);
            await WaitForGarbageCollectionAsync(storageKey, ct);

            Chunk? chunk = await _layouts.FindChunkAsync(chunkHash, ct);
            if (chunk is null || chunk.PlainSizeBytes <= 0 || !await _storage.ExistsAsync(storageKey))
            {
                throw new EntityNotFoundException(nameof(Chunk), "Chunk is not available for reuse.");
            }

            return await ReuseLoadedDeduplicatedChunkAsync(chunk, storageKey, chunkHash, chunk.PlainSizeBytes, userId, ct);
        }

        private async Task<Chunk> SaveChunkUpsertAsync(
            Chunk chunk,
            byte[] chunkHash,
            string storageKey,
            Guid userId,
            CancellationToken ct)
        {
            using ChunkUpsertConflictScope conflictScope = new();
            try
            {
                await _dbContext.SaveChangesAsync(ct);
                return chunk;
            }
            catch (DbUpdateException ex) when (ChunkUpsertConflictScope.IsConflict(ex))
            {
                _logger.LogDebug("Chunk {Hash} metadata was upserted concurrently, reloading", storageKey);
                DetachPendingChunkUpsert(chunkHash, userId);
            }

            Chunk existing = await LoadExistingChunkAsync(chunkHash, storageKey, ct);
            SetPlainSize(existing, chunk.PlainSizeBytes);
            await EnsureOwnershipAsync(chunkHash, userId, ct);

            try
            {
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ChunkUpsertConflictScope.IsConflict(ex))
            {
                _logger.LogDebug("Chunk {Hash} ownership was upserted concurrently, reusing existing metadata", storageKey);
                DetachPendingChunkUpsert(chunkHash, userId);
            }

            return existing;
        }

        private async Task<Chunk> LoadExistingChunkAsync(byte[] chunkHash, string storageKey, CancellationToken ct)
        {
            return await _dbContext.Chunks.FirstOrDefaultAsync(c => c.Hash == chunkHash, ct)
                ?? throw new InvalidOperationException($"Chunk {storageKey} was inserted concurrently but could not be reloaded.");
        }

        private void DetachPendingChunkUpsert(byte[] chunkHash, Guid userId)
        {
            foreach (EntityEntry? entry in _dbContext.ChangeTracker.Entries().ToArray())
            {
                if (entry.State != EntityState.Added)
                {
                    continue;
                }

                if (entry.Entity is Chunk chunk && chunk.Hash.SequenceEqual(chunkHash))
                {
                    entry.State = EntityState.Detached;
                    continue;
                }

                if (entry.Entity is ChunkOwnership ownership
                    && ownership.OwnerId == userId
                    && ownership.ChunkHash.SequenceEqual(chunkHash))
                {
                    entry.State = EntityState.Detached;
                }
            }
        }

        private async Task WaitForGarbageCollectionAsync(string storageKey, CancellationToken ct)
        {
            int waitedMs = 0;
            while (GarbageCollectorJob.IsChunkBeingDeleted(storageKey) && waitedMs < GcWaitMaxMs)
            {
                _logger.LogInformation("Chunk {Hash} is being GC'd, waiting...", storageKey);
                await Task.Delay(GcWaitStepMs, ct);
                waitedMs += GcWaitStepMs;
            }

            if (GarbageCollectorJob.IsChunkBeingDeleted(storageKey))
            {
                throw new InvalidOperationException($"Chunk {storageKey} is currently being garbage collected. Please retry.");
            }
        }

        private async Task<Chunk?> TryReuseDeduplicatedChunkAsync(
            Chunk? chunk,
            bool allowCrossUserDeduplication,
            bool existsInStorage,
            string storageKey,
            byte[] chunkHash,
            long plainSizeBytes,
            Guid userId,
            CancellationToken ct)
        {
            if (chunk is null || !allowCrossUserDeduplication || !existsInStorage)
            {
                return null;
            }

            return await ReuseLoadedDeduplicatedChunkAsync(chunk, storageKey, chunkHash, plainSizeBytes, userId, ct);
        }

        private async Task<Chunk> ReuseLoadedDeduplicatedChunkAsync(
            Chunk chunk,
            string storageKey,
            byte[] chunkHash,
            long plainSizeBytes,
            Guid userId,
            CancellationToken ct)
        {
            await RefreshStoredChunkMetadataAsync(chunk, storageKey, plainSizeBytes);
            await EnsureOwnershipAsync(chunkHash, userId, ct);
            return await SaveChunkUpsertAsync(chunk, chunkHash, storageKey, userId, ct);
        }

        private async Task RefreshStoredChunkMetadataAsync(Chunk chunk, string storageKey, long plainSizeBytes)
        {
            bool updated = SetPlainSize(chunk, plainSizeBytes);
            if (chunk.StoredSizeBytes <= 0)
            {
                chunk.StoredSizeBytes = await _storage.GetSizeAsync(storageKey);
                updated = true;
            }

            if (chunk.GCScheduledAfter.HasValue)
            {
                chunk.GCScheduledAfter = null;
                updated = true;
            }

            if (updated)
            {
                _dbContext.Chunks.Update(chunk);
            }
        }

        private async Task<long> WriteChunkAsync(string storageKey, byte[] buffer, int length, CancellationToken ct)
        {
            using MemoryStream chunkStream = new(buffer, 0, length, writable: false);
            return await WriteChunkAsync(storageKey, chunkStream, length, ct);
        }

        private async Task<long> WriteChunkAsync(string storageKey, Stream stream, long length, CancellationToken ct)
        {
            using StoragePressureReservation writeReservation = await _storagePressure.ReserveWriteAsync(length, ct);
            long storedSizeBytes = await _storage.WriteAsync(
                storageKey,
                stream,
                new PipelineContext(),
                cancellationToken: ct);
            writeReservation.Commit();
            return storedSizeBytes;
        }

        private async Task<Chunk> UpsertChunkMetadataAsync(
            Chunk? chunk,
            byte[] chunkHash,
            int plainSizeBytes,
            long storedSizeBytes,
            CancellationToken ct)
        {
            if (chunk is null)
            {
                return await AddChunkMetadataAsync(chunkHash, plainSizeBytes, storedSizeBytes, ct);
            }

            UpdateChunkMetadata(chunk, plainSizeBytes, storedSizeBytes);
            return chunk;
        }

        private async Task<Chunk> AddChunkMetadataAsync(
            byte[] chunkHash,
            int plainSizeBytes,
            long storedSizeBytes,
            CancellationToken ct)
        {
            Chunk chunk = new Chunk
            {
                Hash = chunkHash,
                PlainSizeBytes = plainSizeBytes,
                StoredSizeBytes = storedSizeBytes,
                CompressionAlgorithm = CompressionProcessor.Algorithm
            };
            await _dbContext.Chunks.AddAsync(chunk, ct);
            return chunk;
        }

        private void UpdateChunkMetadata(Chunk chunk, int plainSizeBytes, long storedSizeBytes)
        {
            bool updated = false;
            updated |= ClearGcSchedule(chunk);
            updated |= SetPlainSize(chunk, plainSizeBytes);
            updated |= SetStoredSizeIfMissing(chunk, storedSizeBytes);

            if (updated)
            {
                _dbContext.Chunks.Update(chunk);
            }
        }

        private static bool ClearGcSchedule(Chunk chunk)
        {
            if (!chunk.GCScheduledAfter.HasValue)
            {
                return false;
            }

            chunk.GCScheduledAfter = null;
            return true;
        }

        private static bool SetPlainSize(Chunk chunk, long plainSizeBytes)
        {
            if (chunk.PlainSizeBytes == plainSizeBytes)
            {
                return false;
            }

            chunk.PlainSizeBytes = plainSizeBytes;
            return true;
        }

        private static bool SetStoredSizeIfMissing(Chunk chunk, long storedSizeBytes)
        {
            if (chunk.StoredSizeBytes > 0)
            {
                return false;
            }

            chunk.StoredSizeBytes = storedSizeBytes;
            return true;
        }

        /// <summary>
        /// Stores a chunk if it does not already exist and records ownership.
        /// </summary>
        public async Task<Chunk> UpsertChunkAsync(Guid userId, Stream stream, long length, byte[] expectedHash, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(expectedHash);
            ArgumentOutOfRangeException.ThrowIfNegative(length);

            if (expectedHash.Length != SHA256.HashSizeInBytes)
            {
                throw new ArgumentException("Expected hash must be a SHA-256 digest.", nameof(expectedHash));
            }

            int plainSizeBytes = checked((int)length);
            using HashValidatingReadStream validatingStream = new(stream, length, expectedHash, ct);
            return await UpsertChunkCoreAsync(
                userId,
                plainSizeBytes,
                expectedHash,
                async (storageKey, existsInStorage, cancellationToken) =>
                {
                    long? writtenSizeBytes = null;
                    if (!existsInStorage)
                    {
                        writtenSizeBytes = await WriteChunkAsync(
                            storageKey,
                            validatingStream,
                            length,
                            cancellationToken);
                    }

                    if (!validatingStream.IsValidated)
                    {
                        await validatingStream.CopyToAsync(Stream.Null, cancellationToken);
                    }

                    validatingStream.EnsureValidated();
                    return writtenSizeBytes;
                },
                ct);
        }

        public async Task<Chunk> UpsertChunkAsync(Guid userId, Stream stream, long length, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentOutOfRangeException.ThrowIfNegative(length);

            using MemoryStream ms = new MemoryStream(capacity: checked((int)Math.Min(length, int.MaxValue)));
            await stream.CopyToAsync(ms, ct);

            if (ms.Length != length)
            {
                throw new InvalidOperationException("Unexpected stream length.");
            }

            byte[] buffer = ms.GetBuffer();
            return await UpsertChunkAsync(userId, buffer, (int)ms.Length, ct);
        }

        private async Task EnsureOwnershipAsync(byte[] chunkHash, Guid userId, CancellationToken ct)
        {
            bool ownershipExists = await _dbContext.ChunkOwnerships
                .AnyAsync(co => co.ChunkHash == chunkHash && co.OwnerId == userId, ct);

            if (!ownershipExists)
            {
                await _dbContext.ChunkOwnerships.AddAsync(new ChunkOwnership
                {
                    ChunkHash = chunkHash,
                    OwnerId = userId
                }, ct);
            }
        }
    }
}
