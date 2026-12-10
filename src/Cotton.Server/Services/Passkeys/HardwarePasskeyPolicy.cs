// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using EasyExtensions.Passkeys.Models;

namespace Cotton.Server.Services.Passkeys
{
    public class HardwarePasskeyPolicy
    {
        private readonly HashSet<Guid> _allowedAuthenticators;

        public HardwarePasskeyPolicy(IConfiguration configuration)
        {
            IConfigurationSection section = configuration.GetSection("Authentication:HardwareFido2");
            _allowedAuthenticators = (section.GetSection("AllowedAaguids").Get<Guid[]>() ?? [])
                .Where(model => model != Guid.Empty)
                .ToHashSet();
            TrustRoots = (section.GetSection("AttestationTrustRoots").Get<string[]>() ?? [])
                .Select(Convert.FromBase64String)
                .ToArray();
        }

        public IReadOnlyCollection<byte[]> TrustRoots { get; }

        public bool IsConfigured => _allowedAuthenticators.Count > 0 && TrustRoots.Count > 0;

        public bool IsVerified(RegistrationResult registration)
        {
            return IsConfigured && registration.Trust is AttestationTrust.Trusted
                && !registration.IsBackupEligible && !registration.IsBackedUp
                && _allowedAuthenticators.Contains(registration.AaGuid);
        }

        public bool Accepts(UserPasskeyCredential credential)
        {
            return IsConfigured && credential.HardwareAttestationVerified
                && !credential.IsBackupEligible && !credential.IsBackedUp
                && _allowedAuthenticators.Contains(credential.AaGuid);
        }
    }
}
