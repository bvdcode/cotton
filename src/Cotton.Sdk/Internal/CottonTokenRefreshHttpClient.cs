// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Auth;

namespace Cotton.Sdk.Internal
{
    internal class CottonTokenRefreshHttpClient(
        HttpClient _httpClient,
        CottonSdkOptions _options,
        CottonHttpSender _sender,
        Action<HttpRequestMessage> _applyDefaultHeaders)
    {
        private const int ConfirmTimeoutSeconds = 10;

        public Task<TokenPairDto> SendRefreshAsync(
            string refreshToken,
            bool twoStep,
            CancellationToken cancellationToken)
        {
            string path = Routes.V1.Auth + "/refresh?refreshToken=" + Uri.EscapeDataString(refreshToken);
            if (twoStep)
            {
                path += "&twoStep=true";
            }

            return SendAsync(
                path,
                _httpClient.Timeout,
                cancellationToken,
                (response, deadline) => CottonHttpResponseReader.ReadRequiredJsonAsync<TokenPairDto>(
                    response,
                    HttpMethod.Post,
                    path,
                    deadline,
                    ensureSuccess: true));
        }

        public async Task SendConfirmAsync(string refreshToken, CancellationToken cancellationToken)
        {
            string path = Routes.V1.Auth + "/refresh/confirm?refreshToken=" + Uri.EscapeDataString(refreshToken);
            await SendAsync(
                path,
                GetConfirmTimeout(),
                cancellationToken,
                async (response, deadline) =>
                {
                    await CottonHttpResponseReader
                        .EnsureSuccessAsync(response, HttpMethod.Post, path, deadline)
                        .ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
        }

        private async Task<T> SendAsync<T>(
            string path,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            Func<HttpResponseMessage, CancellationToken, Task<T>> readResponse)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using CancellationTokenSource deadline = new(timeout);
            using HttpRequestMessage request = new(
                HttpMethod.Post,
                CottonRouteUri.Create(_options.BaseAddress, path));
            _applyDefaultHeaders(request);
            using HttpResponseMessage response = await _sender.SendAsync(
                request,
                HttpMethod.Post,
                path,
                deadline.Token).ConfigureAwait(false);
            return await readResponse(response, deadline.Token).ConfigureAwait(false);
        }

        private TimeSpan GetConfirmTimeout()
        {
            TimeSpan configuredTimeout = _httpClient.Timeout;
            TimeSpan maximumTimeout = TimeSpan.FromSeconds(ConfirmTimeoutSeconds);
            return configuredTimeout == Timeout.InfiniteTimeSpan || configuredTimeout > maximumTimeout
                ? maximumTimeout
                : configuredTimeout;
        }
    }
}
