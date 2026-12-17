// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton
{
    /// <summary>
    /// Defines Cotton client metadata headers.
    /// </summary>
    public static class CottonClientHeaders
    {
        /// <summary>
        /// Header containing a user-visible device name for issued sessions.
        /// </summary>
        public const string DeviceName = "X-Cotton-Device-Name";

        /// <summary>
        /// Public attempt identifier echoed alongside the browser's pending sign-in cookie.
        /// </summary>
        public const string SignInAttempt = "X-Cotton-Sign-In-Attempt";

        /// <summary>
        /// Maximum accepted device name length.
        /// </summary>
        public const int DeviceNameMaxLength = 128;
    }
}
