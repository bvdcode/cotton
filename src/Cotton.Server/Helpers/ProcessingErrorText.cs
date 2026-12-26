// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Helpers
{
    internal static class ProcessingErrorText
    {
        public static string ForStorage(string error) => error.Replace("\0", "\\0", StringComparison.Ordinal);
    }
}
