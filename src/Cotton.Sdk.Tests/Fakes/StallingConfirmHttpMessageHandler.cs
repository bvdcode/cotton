// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Cotton.Sdk.Tests.Fakes
{
    internal class StallingConfirmHttpMessageHandler : HttpMessageHandler
    {
        public int ConfirmRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.PathAndQuery ?? string.Empty;
            if (path == Routes.V1.Auth + "/refresh?refreshToken=old-refresh&twoStep=true")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { accessToken = "new-access", refreshToken = "new-refresh" }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (path == Routes.V1.Auth + "/refresh/confirm?refreshToken=new-refresh")
            {
                ConfirmRequests++;
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }
    }
}
