// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticAssets;

namespace Cotton.Server.IntegrationTests.Helpers
{
    public static class EndpointAccessReader
    {
        private const string AnyMethod = "*";
        private static readonly string[] _staticFallbacks = ["{**path:file}", "{*path:nonfile}"];

        public static IReadOnlyDictionary<EndpointKey, EndpointAccessLevel> Read(EndpointDataSource source)
        {
            return source.Endpoints
                .OfType<RouteEndpoint>()
                .Where(endpoint => endpoint.Metadata.GetMetadata<StaticAssetDescriptor>() is null
                    && !_staticFallbacks.Contains(endpoint.RoutePattern.RawText))
                .SelectMany(endpoint => GetMethods(endpoint).Select(method => (
                    Key: new EndpointKey(method, endpoint.RoutePattern.RawText!.TrimStart('/')),
                    Level: GetLevel(endpoint))))
                .Distinct()
                .ToDictionary(endpoint => endpoint.Key, endpoint => endpoint.Level);
        }

        private static IReadOnlyList<string> GetMethods(RouteEndpoint endpoint)
            => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods is { Count: > 0 } methods
                ? methods
                : [AnyMethod];

        private static EndpointAccessLevel GetLevel(RouteEndpoint endpoint)
        {
            IReadOnlyList<IAuthorizeData> requirements = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            if (requirements.Count == 0 || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                return EndpointAccessLevel.Public;
            }
            if (requirements.Any(requirement => requirement.Roles == nameof(UserRole.Admin)))
            {
                return EndpointAccessLevel.Administrator;
            }
            return requirements.Any(requirement => requirement.Policy is not null || requirement.AuthenticationSchemes is not null)
                ? EndpointAccessLevel.Credential
                : EndpointAccessLevel.SignedIn;
        }
    }
}
