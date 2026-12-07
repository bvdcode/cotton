// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Crypto;
using Cotton.Database.Models.Enums;
using EasyExtensions.EntityFrameworkCore.Abstractions;
using System.ComponentModel.DataAnnotations.Schema;
using System.Net;

namespace Cotton.Database.Models
{
    [Table("server_settings")]
    public class CottonServerSettings : BaseEntity<Guid>
    {
        [Column("encryption_threads")]
        public int EncryptionThreads { get; set; }

        [Column("cipher_chunk_size_bytes")]
        public int CipherChunkSizeBytes { get; set; }

        [Column("compression_level")]
        public int CompressionLevel { get; set; }

        [Column("max_chunk_size_bytes")]
        public int MaxChunkSizeBytes { get; set; }

        [Column("session_timeout_hours")]
        public int SessionTimeoutHours { get; set; }

        [Column("allow_cross_user_deduplication")]
        public bool AllowCrossUserDeduplication { get; set; }

        [Column("allow_global_indexing")]
        public bool AllowGlobalIndexing { get; set; }

        [Column("telemetry_enabled")]
        public bool TelemetryEnabled { get; set; }

        [Column("disable_version_check")]
        public bool DisableVersionCheck { get; set; }

        [Column("timezone")]
        public string Timezone { get; set; } = null!;

        [Column("instance_id")]
        public Guid InstanceId { get; set; }

        [Column("public_base_url")]
        public string PublicBaseUrl { get; set; } = null!;

        [Column("trusted_proxy_ip_address")]
        public IPAddress? TrustedProxyIpAddress { get; set; }

        [Column("trusted_proxy_prefix_length")]
        public byte? TrustedProxyPrefixLength { get; set; }

        [Column("smtp_server_address")]
        public string? SmtpServerAddress { get; set; }

        [Column("smtp_server_port")]
        public int? SmtpServerPort { get; set; }

        [Column("smtp_username")]
        public string? SmtpUsername { get; set; }

        [Column("smtp_sender_email")]
        public string? SmtpSenderEmail { get; set; }

        [Column("smtp_use_ssl")]
        public bool SmtpUseSsl { get; set; }

        [Column("s3_access_key_id")]
        public string? S3AccessKeyId { get; set; }

        [Column("s3_bucket_name")]
        public string? S3BucketName { get; set; }

        [Column("s3_region")]
        public string? S3Region { get; set; }

        /// <summary>
        /// S3-compatible endpoint URL.
        /// </summary>
        [Column("s3_endpoint_url")]
        public string? S3EndpointUrl { get; set; }

        [Column("email_mode")]
        public EmailMode EmailMode { get; set; }

        [Column("compution_mode")]
        public ComputionMode ComputionMode { get; set; }

        [Column("remote_computation_runner_url")]
        public string? RemoteComputationRunnerUrl { get; set; }

        [Column("storage_type")]
        public StorageType StorageType { get; set; }

        [Column("server_usage")]
        public ServerUsage[] ServerUsage { get; set; } = [];

        [Column("storage_space_mode")]
        public StorageSpaceMode StorageSpaceMode { get; set; }

        [Column("default_user_storage_quota_bytes")]
        public long? DefaultUserStorageQuotaBytes { get; set; }

        [Column("default_user_template_node_id")]
        public Guid? DefaultUserTemplateNodeId { get; set; }

        [Column("totp_max_failed_attempts")]
        public int TotpMaxFailedAttempts { get; set; }

        [Column("authentication_policy")]
        public AuthenticationPolicy AuthenticationPolicy { get; set; }

        [Column("oidc_client_id")]
        public string? OidcClientId { get; set; }

        [Column("oidc_issuer")]
        public string? OidcIssuer { get; set; }

        [Column("cloud_services_token_encrypted")]
        public string? CloudServicesTokenEncrypted { get; set; }

        [Column("oidc_client_secret_encrypted")]
        public string? OidcClientSecretEncrypted { get; set; }

        [Column("s3_secret_access_key_encrypted")]
        public string? S3SecretAccessKeyEncrypted { get; set; }

        [Column("smtp_password_encrypted")]
        public string? SmtpPasswordEncrypted { get; set; }

        [Column("geo_ip_lookup_mode")]
        public GeoIpLookupMode GeoIpLookupMode { get; set; }

        [Column("custom_geo_ip_lookup_url")]
        public string? CustomGeoIpLookupUrl { get; set; }

        /// <summary>
        /// Returns a stable public fingerprint of <see cref="InstanceId" /> for relay and
        /// integration contracts that must not expose the raw instance identifier.
        /// </summary>
        public string GetInstanceIdHash()
        {
            return InstanceId.ToString().Sha256();
        }

        public TimeZoneInfo GetTimezoneInfo()
        {
            if (string.IsNullOrEmpty(Timezone))
            {
                return TimeZoneInfo.Utc;
            }
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(Timezone);
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }
}
