// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using NUnit.Framework;
using System.Net;
using System.Security.Claims;

namespace Cotton.Server.IntegrationTests
{
    public class PasswordVerificationRateLimitingTests
    {
        [Test]
        public async Task PasswordVerificationSharesBudgetAcrossEndpointsAndAddressesForOneAccount()
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddEndpointRateLimiting();

            await using WebApplication app = builder.Build();
            app.UseEndpointRateLimiting();
            app.MapGet("/verification/first", () => Results.NoContent())
                .RequireRateLimiting(AuthRateLimitPolicies.PasswordVerification);
            app.MapGet("/verification/second", () => Results.NoContent())
                .RequireRateLimiting(AuthRateLimitPolicies.PasswordVerification);
            await app.StartAsync();

            TestServer server = app.GetTestServer();
            Guid firstUser = Guid.NewGuid();
            for (int i = 0; i < 5; i++)
            {
                HttpContext first = await SendAsync(server, "/verification/first", firstUser, IPAddress.Loopback);
                HttpContext second = await SendAsync(server, "/verification/second", firstUser, IPAddress.IPv6Loopback);
                Assert.That(first.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
                Assert.That(second.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
            }

            HttpContext limited = await SendAsync(server, "/verification/first", firstUser, IPAddress.Loopback);
            HttpContext otherAccount = await SendAsync(server, "/verification/first", Guid.NewGuid(), IPAddress.Loopback);
            Assert.Multiple(() =>
            {
                Assert.That(limited.Response.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
                Assert.That(limited.Response.Headers.RetryAfter.ToString(), Is.Not.Empty);
                Assert.That(otherAccount.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
            });
        }

        private static Task<HttpContext> SendAsync(TestServer server, string path, Guid userId, IPAddress address)
        {
            return server.SendAsync(context =>
            {
                context.Request.Method = HttpMethods.Get;
                context.Request.Path = path;
                context.Connection.RemoteIpAddress = address;
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, userId.ToString("D"))], "Testing"));
            });
        }
    }
}
