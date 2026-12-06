// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Server.Providers;
using EasyExtensions.Passkeys;
using EasyExtensions.Passkeys.Models;

namespace Cotton.Server.Services.Passkeys
{
    public class PasskeyServerFactory(SettingsProvider settings, HardwarePasskeyPolicy hardware) : IPasskeyServerFactory
    {
        public async Task<IPasskeyServer> CreateAsync(CancellationToken cancellationToken)
        {
            Uri publicBaseUri = new(await settings.GetPublicBaseUrlAsync(cancellationToken), UriKind.Absolute);
            return new PasskeyServer(new PasskeyServerOptions(
                publicBaseUri.IdnHost,
                Constants.ProductName,
                [publicBaseUri.GetLeftPart(UriPartial.Authority)])
            {
                UserVerification = UserVerificationRequirement.Required,
                AttestationTrustRoots = hardware.TrustRoots,
            });
        }
    }
}
