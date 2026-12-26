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
using Cotton.Server.Handlers.Auth;
using Cotton.Server.Models;
using Cotton.Server.Models.Dto;
using Cotton.Server.Providers;
using EasyExtensions;
using EasyExtensions.Abstractions;
using EasyExtensions.AspNetCore.Authorization.Abstractions;
using EasyExtensions.AspNetCore.Extensions;
using EasyExtensions.EntityFrameworkCore.Database;
using EasyExtensions.Helpers;
using EasyExtensions.Models.Enums;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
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
        IHttpContextAccessor _httpContextAccessor,
        INotificationsProvider _notifications,
        IGeoLookupService _geoLookup,
        RecentFactorProof _factorProof,
        ILogger<AuthSessionIssuer> _logger)
    {
        internal const string AuthenticationMethodClaim = "cam";
        internal const string OpenIdApprovalPrefix = "oidc.";

        private const string AppApprovalMethodClaim = "app_approval";
        private const string UnknownGeoLabel = "Unknown";

        internal static bool IsDirectOpenIdSession(ClaimsPrincipal principal) =>
            principal.HasClaim(AuthenticationMethodClaim, nameof(AuthType.OpenIdConnect));

        internal static bool HasOpenIdAuthentication(ClaimsPrincipal principal) =>
            IsDirectOpenIdSession(principal)
            || (principal.HasClaim(AuthenticationMethodClaim, nameof(AuthType.OAuth))
                && principal.HasClaim(AppApprovalMethodClaim, nameof(AuthType.OpenIdConnect)));

        public async Task<AuthSessionResponseDto> SignInAsync(
            User user,
            bool trustDevice,
            AuthType authType,
            CancellationToken cancellationToken = default,
            Guid? passkeyId = null)
        {
            var (dbToken, accessToken, refreshToken) = await CreateSessionTokensAsync(user, trustDevice, authType);
            Action? recordProof = null;
            if (authType is AuthType.TimeBasedOneTimePassword or AuthType.Passkey)
            {
                recordProof = _factorProof.Prepare(user.Id, dbToken.SessionId!);
            }

            await SaveSessionAsync(user, dbToken, passkeyId, cancellationToken);
            recordProof?.Invoke();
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

        private async Task SaveSessionAsync(User user, ExtendedRefreshToken token, Guid? passkeyId, CancellationToken ct)
        {
            try
            {
                await using IDbContextTransaction tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                IQueryable<User> current = _dbContext.Users.Where(row => row.Id == user.Id && row.PasswordPhc == user.PasswordPhc);
                if (token.AuthType == AuthType.TimeBasedOneTimePassword)
                {
                    current = current.Where(row => row.IsTotpEnabled && row.TotpSecretEncrypted == user.TotpSecretEncrypted);
                }
                if (token.AuthType == AuthType.Passkey)
                {
                    current = current.Where(row => _dbContext.UserPasskeyCredentials
                        .Any(key => key.UserId == row.Id && key.Id == passkeyId));
                }
                if (!await current.AnyAsync(ct))
                {
                    throw new SignInFactorExpiredException();
                }

                await _dbContext.RefreshTokens.AddAsync(token, ct);
                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception ex) when (FactorEnrollmentConflict.IsConcurrentUpdate(ex))
            {
                _logger.LogInformation("Account changed during sign-in for user {UserId}.", user.Id);
                throw new SignInFactorExpiredException();
            }
        }

        internal Task<(ExtendedRefreshToken DbToken, string AccessToken, string RefreshToken)> CreateAppSessionAsync(
            User user, bool approvedViaOpenId) =>
            CreateSessionTokensAsync(user, trustDevice: true, AuthType.OAuth, approvedViaOpenId: approvedViaOpenId);

        internal Task<(ExtendedRefreshToken DbToken, string AccessToken, string RefreshToken)> RotateSessionAsync(
            User user, ExtendedRefreshToken current, string verifiedRefreshToken)
        {
            bool approvedViaOpenId = current.AuthType == AuthType.OAuth
                && verifiedRefreshToken.StartsWith(OpenIdApprovalPrefix, StringComparison.Ordinal);
            return CreateSessionTokensAsync(user, current.IsTrusted, current.AuthType, current.SessionId, approvedViaOpenId);
        }

        private string CreateAccessToken(User user, string sessionId, AuthType method, bool approvedViaOpenId)
        {
            return _tokens.CreateToken(x =>
            {
                if (approvedViaOpenId)
                {
                    x.Add(AppApprovalMethodClaim, nameof(AuthType.OpenIdConnect));
                }
                return x.Add(JwtRegisteredClaimNames.Sub, user.Id.ToString())
                    .Add(JwtRegisteredClaimNames.Name, user.Username)
                    .Add(JwtRegisteredClaimNames.Sid, sessionId)
                    .Add(AuthenticationMethodClaim, method.ToString())
                    .Add(ClaimTypes.Name, user.Username)
                    .Add(ClaimTypes.Role, user.Role.ToString());
            });
        }

        private async Task<(ExtendedRefreshToken DbToken, string AccessToken, string RefreshToken)> CreateSessionTokensAsync(
            User user,
            bool trustDevice,
            AuthType authType,
            string? sessionId = null,
            bool approvedViaOpenId = false)
        {
            HttpRequest request = GetRequest();
            IPAddress ipAddress = request.GetTrustedClientIPAddress();
            GeoLookupResult? lookup = await _geoLookup.TryLookupAsync(ipAddress);
            (string City, string Region, string Country) geo = ResolveRefreshTokenGeoFields(lookup);
            sessionId ??= StringHelpers.CreateRandomString(AuthConstants.RefreshTokenLength);
            string refreshToken = StringHelpers.CreateRandomString(AuthConstants.RefreshTokenLength);
            if (approvedViaOpenId)
            {
                refreshToken = OpenIdApprovalPrefix + refreshToken;
            }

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
            return (dbToken, CreateAccessToken(user, sessionId, authType, approvedViaOpenId), refreshToken);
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
