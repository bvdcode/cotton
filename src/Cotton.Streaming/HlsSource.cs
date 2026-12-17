// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming
{
    public record HlsSource(Guid Id, Func<Stream> OpenRead, bool PreferCues, (int Width, int Height)? Dimensions)
    {
        internal HlsInputKey InputKey => new(Id, PreferCues);
    }
}
