// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton;
using Cotton.Auth;
using Cotton.Database;
using Cotton.Database.Models;
using Cotton.Server.Abstractions;
using Cotton.Server.Auth;
using Cotton.Server.Extensions;
using Cotton.Server.Helpers;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Providers;
using EasyExtensions;
using EasyExtensions.Abstractions;
using EasyExtensions.AspNetCore.Authorization.Abstractions;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.AspNetCore.Exceptions;
using EasyExtensions.EntityFrameworkCore.Database;
using EasyExtensions.Helpers;
using EasyExtensions.Models.Enums;
using Mapster;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;

namespace Cotton.Server.Services
{
    public class AuthSessionIssuer(
        CottonDbContext _dbContext,
        ITokenProvider _tokens,
        SettingsProvider _settings,
        InstanceAuthenticationPolicy _authenticationPolicy,
        IHttpContextAccessor _httpContextAccessor,
        INotificationsProvider _notifications,
        IGeoLookupService _geoLookup,
        ILogger<AuthSessionIssuer> _logger)
    {
        private const string UnknownGeoLabel = "Unknown";

        public async Task<AuthSessionResponseDto> SignInAsync(
            User user,
            bool trustDevice,
            AuthType authType,
            CancellationToken cancellationToken = default)
        {
            var (dbToken, refreshToken) = await CreateRefreshTokenAsync(user, trustDevice, authType, cancellationToken: cancellationToken);
            string accessToken = CreateAccessToken(user, dbToken.SessionId!, authType);
            await _dbContext.RefreshTokens.AddAsync(dbToken, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            AddRefreshTokenToCookies(refreshToken, trustDevice);

            HttpRequest request = GetRequest();
            await _notifications.SendSuccessfulLoginAsync(
                _geoLookup,
                _settings,
                _logger,
                user.Id,
                dbToken.IpAddress,
                request.Headers.UserAgent);

            return new()
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                User = user.Adapt<UserDto>()
            };
        }

        public string CreateAccessToken(User user, string sessionId, AuthType authType)
        {
            return _tokens.CreateToken(x =>
            {
                return x.Add(JwtRegisteredClaimNames.Sub, user.Id.ToString())
                    .Add(JwtRegisteredClaimNames.Name, user.Username)
                    .Add(JwtRegisteredClaimNames.Sid, sessionId)
                    .Add(InstanceAuthenticationPolicy.AuthenticationMethodClaim, authType.ToString())
                    .Add(ClaimTypes.Name, user.Username)
                    .Add(ClaimTypes.Role, user.Role.ToString());
            });
        }

        public async Task<(ExtendedRefreshToken DbToken, string RefreshToken)> CreateRefreshTokenAsync(
            User user,
            bool trustDevice,
            AuthType authType,
            string? sessionId = null,
            CancellationToken cancellationToken = default)
        {
            if (!await _authenticationPolicy.AllowsAsync(authType, cancellationToken))
            {
                throw new BadRequestException<User>("This sign-in method does not meet the server authentication policy.");
            }

            HttpRequest request = GetRequest();
            IPAddress ipAddress = request.GetTrustedClientIPAddress();
            GeoLookupResult? lookup = await _geoLookup.TryLookupAsync(ipAddress);
            (string City, string Region, string Country) geo = ResolveRefreshTokenGeoFields(lookup);
            sessionId ??= StringHelpers.CreateRandomString(AuthConstants.RefreshTokenLength);
            string refreshToken = StringHelpers.CreateRandomString(AuthConstants.RefreshTokenLength);
            ExtendedRefreshToken dbToken = new()
            {
                RevokedAt = null,
                UserId = user.Id,
                City = geo.City,
                SessionId = sessionId,
                Region = geo.Region,
                IsTrusted = trustDevice,
                Country = geo.Country,
                AuthType = authType,
                IpAddress = ipAddress,
                UserAgent = request.Headers.UserAgent.ToString(),
                Token = HashRefreshToken(refreshToken),
                Device = ResolveDeviceName(request),
            };
            return (dbToken, refreshToken);
        }

        public void AddRefreshTokenToCookies(string refreshToken, bool trustDevice)
        {
            const int yearHours = 24 * 365;
            int sessionTimeoutHours = _settings.GetServerSettings().SessionTimeoutHours;
            GetResponse().Cookies.Append(AuthConstants.RefreshTokenCookie, refreshToken, new CookieOptions
            {
                Secure = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Expires = DateTimeOffset.UtcNow.AddHours(trustDevice ? yearHours : sessionTimeoutHours)
            });
        }

        public static string HashRefreshToken(string refreshToken)
        {
            return Hasher.ToHexStringHash(Hasher.HashData(Encoding.UTF8.GetBytes(refreshToken)));
        }

        private HttpRequest GetRequest()
        {
            return _httpContextAccessor.HttpContext?.Request
                ?? throw new InvalidOperationException("HTTP request is required to issue an auth session.");
        }

        private HttpResponse GetResponse()
        {
            return _httpContextAccessor.HttpContext?.Response
                ?? throw new InvalidOperationException("HTTP response is required to issue an auth session.");
        }

        private static (string City, string Region, string Country) ResolveRefreshTokenGeoFields(
            GeoLookupResult? lookup)
        {
            return (
                NormalizeGeoField(lookup?.City),
                NormalizeGeoField(lookup?.Region),
                NormalizeGeoField(lookup?.Country));
        }

        private static string NormalizeGeoField(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? UnknownGeoLabel : value;
        }

        private static string ResolveDeviceName(HttpRequest request)
        {
            string? clientDeviceName = NormalizeDeviceName(request.Headers[CottonClientHeaders.DeviceName].FirstOrDefault());
            return clientDeviceName ?? UserAgentHelpers.GetDevice(request.Headers.UserAgent.ToString());
        }

        private static string? NormalizeDeviceName(string? value)
        {
            string? normalized = value?.Trim();
            if (string.IsNullOrEmpty(normalized))
            {
                return null;
            }

            return normalized;
        }
    }
}
