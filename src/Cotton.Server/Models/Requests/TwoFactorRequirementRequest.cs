// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using System.Text.Json.Serialization;

namespace Cotton.Server.Models.Requests
{
    public record TwoFactorRequirementRequest(
        [property: JsonRequired] bool Enabled, bool ExemptOpenIdFromTwoFactor);
}
