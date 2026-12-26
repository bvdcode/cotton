// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Models
{
    /// <summary>
    /// Represents publicly available information about the Cotton Cloud server.
    /// </summary>
    public class PublicServerInfo
    {
        /// <summary>
        /// Gets or sets the product name.
        /// </summary>
        public string Product { get; set; } = null!;

        /// <summary>
        /// Gets or sets the stable public hash of this server instance identifier.
        /// </summary>
        /// <remarks>Relay and other public integrations use this fingerprint to recognize the
        /// Cotton instance without exposing the raw internal <c>InstanceId</c>. The value is not
        /// a secret and should remain stable for the lifetime of the instance.</remarks>
        public string InstanceIdHash { get; set; } = null!;

        /// <summary>
        /// Gets or sets a value indicating whether the initial administrator can be created.
        /// </summary>
        public bool CanCreateInitialAdmin { get; set; }

        /// <summary>
        /// Indicates whether visitors can create user accounts by signing in with new credentials.
        /// </summary>
        public bool IsPublicInstance { get; set; }

        /// <summary>The instance has enabled the two-factor authentication setting.</summary>
        public bool RequireTwoFactor { get; set; }

        /// <summary>Sessions authenticated through OpenID Connect are exempt from the two-factor requirement.</summary>
        public bool ExemptOpenIdFromTwoFactor { get; set; }
    }
}
