// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.Services.Streaming
{
    internal record HlsSource(Guid Id, Func<Stream> OpenRead, (int Width, int Height)? Dimensions);
}
