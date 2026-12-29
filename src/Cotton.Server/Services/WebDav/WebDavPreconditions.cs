// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Microsoft.Net.Http.Headers;

namespace Cotton.Server.Services.WebDav
{
    public record WebDavPreconditions(string? IfMatch, string? IfNoneMatch)
    {
        public static WebDavPreconditions None { get; } = new(null, null);

        public static WebDavPreconditions Read(HttpRequest request)
        {
            string ifNoneMatch = request.Headers.IfNoneMatch.ToString();
            return new WebDavPreconditions(
                FileETags.ReadIfMatch(request),
                ifNoneMatch.Length == 0 ? null : ifNoneMatch);
        }

        public bool AreSatisfiedBy(NodeFile? file)
        {
            if (file is null)
            {
                return IfMatch is null;
            }

            return FileETags.MatchesIfMatchHeader(IfMatch, file)
                && (IfNoneMatch is null || !MatchesIfNoneMatch(IfNoneMatch, file));
        }

        private static bool MatchesIfNoneMatch(string ifNoneMatch, NodeFile file)
        {
            EntityTagHeaderValue current = FileETags.CreateContentEntityTag(file);
            return EntityTagHeaderValue.ParseList([ifNoneMatch]).Any(candidate =>
                EntityTagHeaderValue.Any.Equals(candidate)
                || candidate.Compare(current, useStrongComparison: false));
        }
    }
}
