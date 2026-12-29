// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database.Models;
using EasyExtensions.AspNetCore.Exceptions;

namespace Cotton.Server.Handlers.Nodes
{
    public class InvalidFolderCopyException(string message) : BadRequestException<Node>(message);
}
