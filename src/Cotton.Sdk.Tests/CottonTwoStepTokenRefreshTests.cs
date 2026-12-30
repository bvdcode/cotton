// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Auth;
using Cotton.Sdk.Tests.Fakes;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net;

namespace Cotton.Sdk.Tests
{
    public class CottonTwoStepTokenRefreshTests
    {
        [Test]
        public async Task DisabledTwoStepRefreshKeepsTheExistingRequestSequence()
        {
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            ObservingTokenStore store = await CreateStoreAsync();
            await using CottonCloudClient client = CreateClient(handler, store, twoStepRefresh: false);

            await client.Auth.RefreshAsync();

            Assert.That(handler.Requests.Select(request => request.PathAndQuery), Is.EqualTo(new[]
            {
                "/api/v1/auth/refresh?refreshToken=old-refresh",
            }));
        }

        [Test]
        public async Task ConfirmationIsSentAfterTheReplacementIsSaved()
        {
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            ObservingTokenStore store = await CreateStoreAsync();
            handler.Enqueue(_ =>
            {
                Assert.That(store.SaveCompleted, Is.True);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            });
            await using CottonCloudClient client = CreateClient(handler, store, twoStepRefresh: true);

            await client.Auth.RefreshAsync();

            Assert.That(handler.Requests.Select(request => request.PathAndQuery), Is.EqualTo(new[]
            {
                "/api/v1/auth/refresh?refreshToken=old-refresh&twoStep=true",
                "/api/v1/auth/refresh/confirm?refreshToken=new-refresh",
            }));
        }

        [Test]
        public async Task ConfirmationIsNotSentWhenSavingTheReplacementFails()
        {
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            ObservingTokenStore store = await CreateStoreAsync();
            store.FailSave = true;
            await using CottonCloudClient client = CreateClient(handler, store, twoStepRefresh: true);

            await Assert.ThrowsAsync<IOException>(async () => await client.Auth.RefreshAsync());

            Assert.That(handler.Requests.Select(request => request.PathAndQuery), Is.EqualTo(new[]
            {
                "/api/v1/auth/refresh?refreshToken=old-refresh&twoStep=true",
            }));
        }

        [TestCase(HttpStatusCode.NotFound)]
        [TestCase(HttpStatusCode.InternalServerError)]
        public async Task ConfirmationFailureKeepsTheNewSession(HttpStatusCode status)
        {
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            handler.Enqueue(status, "confirmation failed");
            ObservingTokenStore store = await CreateStoreAsync();
            await using CottonCloudClient client = CreateClient(handler, store, twoStepRefresh: true);

            TokenPairDto refreshed = await client.Auth.RefreshAsync();
            TokenPairDto? stored = await store.GetAsync();

            Assert.Multiple(() =>
            {
                Assert.That(refreshed.RefreshToken, Is.EqualTo("new-refresh"));
                Assert.That(stored?.RefreshToken, Is.EqualTo("new-refresh"));
                Assert.That(handler.Requests, Has.Count.EqualTo(2));
            });
        }

        [Test]
        public async Task ConfirmationNetworkFailureKeepsTheNewSession()
        {
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            handler.Enqueue(_ => throw new HttpRequestException("Confirmation connection failed."));
            ObservingTokenStore store = await CreateStoreAsync();
            RecordingLoggerFactory loggerFactory = new();
            await using CottonCloudClient client = CreateClient(
                handler,
                store,
                twoStepRefresh: true,
                loggerFactory);

            TokenPairDto refreshed = await client.Auth.RefreshAsync();

            Assert.Multiple(() =>
            {
                Assert.That(refreshed.RefreshToken, Is.EqualTo("new-refresh"));
                Assert.That(loggerFactory.Entries.Any(static entry =>
                    entry.Message.Contains("confirmation", StringComparison.OrdinalIgnoreCase)), Is.True);
            });
        }

        [Test]
        public async Task ConfirmationTimeoutKeepsTheNewSession()
        {
            StallingConfirmHttpMessageHandler handler = new();
            ObservingTokenStore store = await CreateStoreAsync();
            RecordingLoggerFactory loggerFactory = new();
            using HttpClient httpClient = new(handler)
            {
                Timeout = TimeSpan.FromMilliseconds(500),
            };
            await using CottonCloudClient client = new(
                httpClient,
                store,
                new CottonSdkOptions
                {
                    BaseAddress = new Uri("https://cotton.test"),
                    TwoStepRefresh = true,
                },
                loggerFactory);
            Stopwatch stopwatch = Stopwatch.StartNew();

            TokenPairDto refreshed = await client.Auth.RefreshAsync();

            stopwatch.Stop();
            Assert.Multiple(() =>
            {
                Assert.That(refreshed.RefreshToken, Is.EqualTo("new-refresh"));
                Assert.That(handler.ConfirmRequests, Is.EqualTo(1));
                Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
                Assert.That(loggerFactory.Entries.Any(static entry =>
                    entry.Message.Contains("confirmation", StringComparison.OrdinalIgnoreCase)), Is.True);
            });
        }

        [Test]
        public async Task ConfirmationRequestRedactsRefreshTokenInLogs()
        {
            const string refreshToken = "secret-confirm-refresh";
            QueuedHttpMessageHandler handler = new();
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken });
            handler.Enqueue(HttpStatusCode.NotFound, "confirmation failed");
            ObservingTokenStore store = await CreateStoreAsync();
            RecordingLoggerFactory loggerFactory = new();
            await using CottonCloudClient client = CreateClient(
                handler,
                store,
                twoStepRefresh: true,
                loggerFactory);

            await client.Auth.RefreshAsync();

            string logs = string.Join(Environment.NewLine, loggerFactory.Entries.Select(static entry => entry.Message));
            Assert.Multiple(() =>
            {
                Assert.That(logs, Does.Not.Contain(refreshToken));
                Assert.That(logs, Does.Contain("/api/v1/auth/refresh/confirm?refreshToken=***"));
            });
        }

        [Test]
        public async Task LostRefreshResponseCanBeRetriedWithTheOriginalToken()
        {
            QueuedHttpMessageHandler handler = new();
            handler.Enqueue(_ => throw new HttpRequestException("Response was lost."));
            handler.EnqueueJson(HttpStatusCode.OK, new { accessToken = "new-access", refreshToken = "new-refresh" });
            handler.Enqueue(HttpStatusCode.NoContent);
            ObservingTokenStore store = await CreateStoreAsync();
            await using CottonCloudClient client = CreateClient(handler, store, twoStepRefresh: true);

            await Assert.ThrowsAsync<CottonTokenRefreshException>(async () => await client.Auth.RefreshAsync());
            TokenPairDto refreshed = await client.Auth.RefreshAsync();

            Assert.Multiple(() =>
            {
                Assert.That(refreshed.RefreshToken, Is.EqualTo("new-refresh"));
                Assert.That(handler.Requests.Select(request => request.PathAndQuery), Is.EqualTo(new[]
                {
                    "/api/v1/auth/refresh?refreshToken=old-refresh&twoStep=true",
                    "/api/v1/auth/refresh?refreshToken=old-refresh&twoStep=true",
                    "/api/v1/auth/refresh/confirm?refreshToken=new-refresh",
                }));
            });
        }

        private static async Task<ObservingTokenStore> CreateStoreAsync()
        {
            ObservingTokenStore store = new();
            await store.SaveAsync(new TokenPairDto { AccessToken = "old-access", RefreshToken = "old-refresh" });
            store.ResetSaveObservation();
            return store;
        }

        private static CottonCloudClient CreateClient(
            QueuedHttpMessageHandler handler,
            ObservingTokenStore store,
            bool twoStepRefresh,
            ILoggerFactory? loggerFactory = null)
        {
            return new CottonCloudClient(
                new HttpClient(handler),
                store,
                new CottonSdkOptions
                {
                    BaseAddress = new Uri("https://cotton.test"),
                    TwoStepRefresh = twoStepRefresh,
                },
                loggerFactory);
        }
    }
}
