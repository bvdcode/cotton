// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using EasyExtensions.Mediator.Contracts;

namespace Cotton.Server.Handlers.Auth
{
    public record GetUnenrolledSignInQuery : IRequest<(Guid UserId, string AttemptId)?>;
}
