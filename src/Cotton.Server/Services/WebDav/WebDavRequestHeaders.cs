// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>
using System.Text.RegularExpressions;

namespace Cotton.Server.Services.WebDav
{
    public static partial class WebDavRequestHeaders
    {
        public const string WebDavRoute = "/api/v1/webdav/";
        private static readonly TimeSpan _maxLockTimeout = TimeSpan.FromHours(1);
        private static readonly string WebDavPrefix = WebDavRoute.TrimEnd(WebDavPathResolver.PathSeparator);

        public static string? GetLockToken(IHeaderDictionary headers)
        {
            string lockTokenHeader = headers["Lock-Token"].ToString();
            if (!string.IsNullOrWhiteSpace(lockTokenHeader))
            {
                return lockTokenHeader.Trim().Trim('<', '>');
            }

            return ReadIfTokens(headers).FirstOrDefault();
        }

        public static IReadOnlySet<string> GetLockTokens(IHeaderDictionary headers)
        {
            HashSet<string> tokens = [.. ReadIfTokens(headers)];
            if (GetLockToken(headers) is string token)
            {
                tokens.Add(token);
            }
            return tokens;
        }

        private static IEnumerable<string> ReadIfTokens(IHeaderDictionary headers)
        {
            return IfLockToken().Matches(headers["If"].ToString()).Select(match => match.Groups["token"].Value);
        }

        [GeneratedRegex("<(?<token>opaquelocktoken:[^>]+)>", RegexOptions.IgnoreCase)]
        private static partial Regex IfLockToken();

        public static TimeSpan GetLockTimeout(IHeaderDictionary headers)
        {
            string value = headers["Timeout"].ToString();
            TimeSpan requested = !string.IsNullOrWhiteSpace(value)
                && value.StartsWith("Second-", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(value["Second-".Length..], out int seconds)
                && seconds > 0
                    ? TimeSpan.FromSeconds(seconds)
                    : _maxLockTimeout;
            return requested < _maxLockTimeout ? requested : _maxLockTimeout;
        }

        public static int GetDepth(IHeaderDictionary headers)
        {
            string? depth = headers["Depth"].FirstOrDefault()?.Split(',')[0].Trim();
            return depth?.ToLowerInvariant() switch
            {
                "0" => 0,
                "infinity" => 25,
                _ => 1,
            };
        }

        public static string? GetDestinationPath(IHeaderDictionary headers)
        {
            string? destination = headers["Destination"].FirstOrDefault();
            if (string.IsNullOrEmpty(destination))
            {
                return null;
            }

            if (Uri.TryCreate(destination, UriKind.RelativeOrAbsolute, out Uri? uri))
            {
                destination = uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString;
            }

            destination = Uri.UnescapeDataString(destination);
            int prefixIndex = destination.IndexOf(WebDavPrefix, StringComparison.OrdinalIgnoreCase);
            if (prefixIndex >= 0)
            {
                destination = destination[(prefixIndex + WebDavPrefix.Length)..]
                    .TrimStart(WebDavPathResolver.PathSeparator);
            }

            return destination.Trim(WebDavPathResolver.PathSeparator);
        }

        public static bool GetOverwrite(IHeaderDictionary headers)
        {
            string? overwrite = headers["Overwrite"].FirstOrDefault();
            return !string.Equals(overwrite, "F", StringComparison.OrdinalIgnoreCase);
        }
    }
}
