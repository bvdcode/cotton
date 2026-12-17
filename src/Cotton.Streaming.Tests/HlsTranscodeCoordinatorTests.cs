// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming.Tests
{
    public class HlsTranscodeCoordinatorTests
    {
        [Test]
        public void Constructor_RejectsNonPositiveProbeLimit()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => _ = CreateCoordinator(maxConcurrentProbes: 0));
        }

        [Test]
        public async Task EnterTranscodeAsync_QueuesAboveConfiguredLimit()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentTranscodes: 2);
            Task<IAsyncDisposable> queued;

            await using (IAsyncDisposable first =
                await coordinator.EnterTranscodeAsync(CancellationToken.None))
            await using (IAsyncDisposable second =
                await coordinator.EnterTranscodeAsync(CancellationToken.None))
            {
                queued = coordinator.EnterTranscodeAsync(CancellationToken.None).AsTask();
                Assert.That(queued.IsCompleted, Is.False);
            }

            await using IAsyncDisposable admitted =
                await queued.WaitAsync(TimeSpan.FromSeconds(1));
        }

        [Test]
        public async Task EnterTranscodeAsync_CancelledWaiterDoesNotConsumePermit()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentTranscodes: 1);
            using CancellationTokenSource cancellation = new();

            await using (IAsyncDisposable first =
                await coordinator.EnterTranscodeAsync(CancellationToken.None))
            {
                Task<IAsyncDisposable> cancelled = coordinator
                    .EnterTranscodeAsync(cancellation.Token)
                    .AsTask();
                await cancellation.CancelAsync();

                await Assert.CatchAsync<OperationCanceledException>(
                    async () => await cancelled.WaitAsync(TimeSpan.FromSeconds(1)));
            }

            await using IAsyncDisposable admitted = await coordinator
                .EnterTranscodeAsync(CancellationToken.None)
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(1));
        }

        [Test]
        public async Task EnterSegmentAsync_SerializesSameKeyWithoutBlockingOtherKeys()
        {
            HlsSegmentKey key = new(new(Guid.NewGuid(), false), "original", 0);
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentTranscodes: 1);
            Task<IAsyncDisposable> sameKey;

            await using (IAsyncDisposable first =
                await coordinator.EnterSegmentAsync(key, CancellationToken.None))
            {
                sameKey = coordinator.EnterSegmentAsync(key, CancellationToken.None).AsTask();
                await using IAsyncDisposable otherKey =
                    await coordinator.EnterSegmentAsync(key with { SegmentIndex = 1 }, CancellationToken.None);

                Assert.Multiple(() =>
                {
                    Assert.That(sameKey.IsCompleted, Is.False);
                    Assert.That(coordinator.SegmentGateCount, Is.EqualTo(2));
                });
            }

            await using (IAsyncDisposable admitted =
                await sameKey.WaitAsync(TimeSpan.FromSeconds(1)))
            {
                Assert.That(coordinator.SegmentGateCount, Is.EqualTo(1));
            }

            Assert.That(coordinator.SegmentGateCount, Is.Zero);
        }

        [Test]
        public async Task EnterSegmentAsync_CancelledWaiterDoesNotPoisonKey()
        {
            HlsSegmentKey key = new(new(Guid.NewGuid(), false), "original", 0);
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentTranscodes: 1);
            using CancellationTokenSource cancellation = new();

            await using (IAsyncDisposable first =
                await coordinator.EnterSegmentAsync(key, CancellationToken.None))
            {
                Task<IAsyncDisposable> cancelled = coordinator
                    .EnterSegmentAsync(key, cancellation.Token)
                    .AsTask();
                await cancellation.CancelAsync();

                await Assert.CatchAsync<OperationCanceledException>(
                    async () => await cancelled.WaitAsync(TimeSpan.FromSeconds(1)));
                Assert.That(coordinator.SegmentGateCount, Is.EqualTo(1));
            }

            await using (IAsyncDisposable admitted =
                await coordinator.EnterSegmentAsync(key, CancellationToken.None))
            {
                Assert.That(coordinator.SegmentGateCount, Is.EqualTo(1));
            }

            Assert.That(coordinator.SegmentGateCount, Is.Zero);
        }

        [Test]
        public async Task EnterProbeAsync_QueuesAboveConfiguredLimit()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentProbes: 2);
            Task<IAsyncDisposable> queued;

            await using (IAsyncDisposable first =
                await coordinator.EnterProbeAsync(CancellationToken.None))
            await using (IAsyncDisposable second =
                await coordinator.EnterProbeAsync(CancellationToken.None))
            {
                queued = coordinator.EnterProbeAsync(CancellationToken.None).AsTask();
                Assert.That(queued.IsCompleted, Is.False);
            }

            await using IAsyncDisposable admitted =
                await queued.WaitAsync(TimeSpan.FromSeconds(1));
        }

        [Test]
        public async Task EnterProbeAsync_CancelledWaiterDoesNotConsumePermit()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator(maxConcurrentProbes: 1);
            using CancellationTokenSource cancellation = new();

            await using (IAsyncDisposable first =
                await coordinator.EnterProbeAsync(CancellationToken.None))
            {
                Task<IAsyncDisposable> cancelled = coordinator
                    .EnterProbeAsync(cancellation.Token)
                    .AsTask();
                await cancellation.CancelAsync();

                await Assert.CatchAsync<OperationCanceledException>(
                    async () => await cancelled.WaitAsync(TimeSpan.FromSeconds(1)));
            }

            await using IAsyncDisposable admitted = await coordinator
                .EnterProbeAsync(CancellationToken.None)
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(1));
        }

        [Test]
        public async Task EnterManifestAsync_SerializesSameManifestWithoutBlockingOthers()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator();
            Guid manifestId = Guid.NewGuid();
            Task<IAsyncDisposable> sameManifest;

            await using (IAsyncDisposable first =
                await coordinator.EnterManifestAsync(manifestId, CancellationToken.None))
            {
                sameManifest = coordinator
                    .EnterManifestAsync(manifestId, CancellationToken.None)
                    .AsTask();
                await using IAsyncDisposable otherManifest =
                    await coordinator.EnterManifestAsync(Guid.NewGuid(), CancellationToken.None);

                Assert.Multiple(() =>
                {
                    Assert.That(sameManifest.IsCompleted, Is.False);
                    Assert.That(coordinator.ManifestGateCount, Is.EqualTo(2));
                });
            }

            await using (IAsyncDisposable admitted =
                await sameManifest.WaitAsync(TimeSpan.FromSeconds(1)))
            {
                Assert.That(coordinator.ManifestGateCount, Is.EqualTo(1));
            }

            Assert.That(coordinator.ManifestGateCount, Is.Zero);
        }

        [Test]
        public async Task EnterManifestAsync_CancelledWaiterDoesNotPoisonManifest()
        {
            HlsTranscodeCoordinator coordinator = CreateCoordinator();
            Guid manifestId = Guid.NewGuid();
            using CancellationTokenSource cancellation = new();

            await using (IAsyncDisposable first =
                await coordinator.EnterManifestAsync(manifestId, CancellationToken.None))
            {
                Task<IAsyncDisposable> cancelled = coordinator
                    .EnterManifestAsync(manifestId, cancellation.Token)
                    .AsTask();
                await cancellation.CancelAsync();

                await Assert.CatchAsync<OperationCanceledException>(
                    async () => await cancelled.WaitAsync(TimeSpan.FromSeconds(1)));
                Assert.That(coordinator.ManifestGateCount, Is.EqualTo(1));
            }

            await using (IAsyncDisposable admitted =
                await coordinator.EnterManifestAsync(manifestId, CancellationToken.None))
            {
                Assert.That(coordinator.ManifestGateCount, Is.EqualTo(1));
            }

            Assert.That(coordinator.ManifestGateCount, Is.Zero);
        }

        private static HlsTranscodeCoordinator CreateCoordinator(
            int maxConcurrentTranscodes = 1,
            int maxConcurrentProbes = 1) =>
            new(maxConcurrentTranscodes, maxConcurrentProbes);
    }
}
