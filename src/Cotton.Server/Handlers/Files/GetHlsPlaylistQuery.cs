// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using Cotton.Server.Services.Streaming;
using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Files
{
    internal record GetHlsPlaylistQuery(
        NodeFile NodeFile, HlsRenditionPlan Rendition, Func<int, string> SegmentUrl) : IRequest<string>;
}
