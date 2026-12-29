// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Server.Services.WebDav;
using Cotton.Validators;
using Microsoft.EntityFrameworkCore;

namespace Cotton.Server.Handlers.WebDav
{
    public class WebDavPutTargetResolver(
        CottonDbContext _dbContext,
        IWebDavPathResolver _pathResolver)
    {
        public async Task<(WebDavPutTarget? Target, WebDavPutFileResult? Error)> ResolveAsync(
            WebDavPutFileRequest request,
            CancellationToken ct)
        {
            WebDavResolveResult existing = await _pathResolver.ResolveMetadataAsync(request.UserId, request.Path, ct);
            WebDavParentResult parentResult = await _pathResolver.GetParentNodeAsync(request.UserId, request.Path, ct);

            WebDavPutFileResult? preValidationFailure = TryGetExistingValidationFailure(existing)
                ?? TryGetParentValidationFailure(parentResult);
            if (preValidationFailure is not null)
            {
                return (null, preValidationFailure);
            }

            string resourceName = parentResult.ResourceName!;
            WebDavPutFileResult? nameFailure = TryGetNameValidationFailure(resourceName);
            if (nameFailure is not null)
            {
                return (null, nameFailure);
            }

            string nameKey = NameValidator.NormalizeAndGetNameKey(resourceName);
            WebDavPutFileResult? validationFailure = await TryGetFolderConflictFailureAsync(
                    userId: request.UserId,
                    parentNodeId: parentResult.ParentNode!.Id,
                    nameKey,
                    layoutId: parentResult.ParentNode.LayoutId,
                    ct)
                ?? TryGetPreconditionFailure(existing, request);

            if (validationFailure is not null)
            {
                return (null, validationFailure);
            }

            return (
                new WebDavPutTarget(existing, parentResult, resourceName, Created: !existing.Found),
                null);
        }

        private static WebDavPutFileResult? TryGetExistingValidationFailure(WebDavResolveResult existing)
        {
            if (existing.Found && existing.IsCollection)
            {
                return Fail(WebDavPutFileError.IsCollection);
            }

            return null;
        }

        private static WebDavPutFileResult? TryGetParentValidationFailure(WebDavParentResult parentResult)
        {
            if (!parentResult.Found || parentResult.ParentNode is null || parentResult.ResourceName is null)
            {
                return Fail(WebDavPutFileError.ParentNotFound);
            }

            return null;
        }

        private static WebDavPutFileResult? TryGetNameValidationFailure(string resourceName)
        {
            if (!NameValidator.TryNormalizeAndValidate(resourceName, out _, out _))
            {
                return Fail(WebDavPutFileError.InvalidName);
            }

            return null;
        }

        private async Task<WebDavPutFileResult?> TryGetFolderConflictFailureAsync(
            Guid userId,
            Guid parentNodeId,
            string nameKey,
            Guid layoutId,
            CancellationToken ct)
        {
            bool folderExists = await _dbContext.Nodes
                .AnyAsync(n => n.ParentId == parentNodeId
                    && n.OwnerId == userId
                    && n.NameKey == nameKey
                    && n.LayoutId == layoutId
                    && n.Type == WebDavPathResolver.DefaultNodeType, ct);

            return folderExists ? Fail(WebDavPutFileError.Conflict) : null;
        }

        private static WebDavPutFileResult? TryGetPreconditionFailure(
            WebDavResolveResult existing,
            WebDavPutFileRequest request)
        {
            WebDavPreconditions preconditions = request.Preconditions ?? WebDavPreconditions.None;
            bool overwriteRejected = existing.NodeFile is not null && !request.Overwrite;
            return overwriteRejected || !preconditions.AreSatisfiedBy(existing.NodeFile)
                ? Fail(WebDavPutFileError.PreconditionFailed)
                : null;
        }

        private static WebDavPutFileResult Fail(WebDavPutFileError error) => new(false, false, error);
    }
}
