// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Cotton.Database;
using Cotton.Database.Models.Enums;
using Cotton.Validators;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;

namespace Cotton.Server.Helpers
{
    public static class FolderNames
    {
        public static Task<HashSet<string>> ReadOccupiedKeysAsync(
            CottonDbContext db,
            Guid folderId,
            Guid ownerId,
            CancellationToken ct)
        {
            IQueryable<string> fileKeys = db.NodeFiles
                .Where(file => file.NodeId == folderId && file.OwnerId == ownerId)
                .Select(file => file.NameKey);
            IQueryable<string> folderKeys = db.Nodes
                .Where(node => node.ParentId == folderId && node.OwnerId == ownerId
                    && node.Type == NodeType.Default)
                .Select(node => node.NameKey);
            return fileKeys.Concat(folderKeys).ToHashSetAsync(StringComparer.Ordinal, ct);
        }

        public static string FindFree(string name, IReadOnlySet<string> occupiedKeys)
        {
            string candidate = name;
            int number = 0;
            while (occupiedKeys.Contains(NameValidator.NormalizeAndGetNameKey(candidate)))
            {
                candidate = AddSuffix(name, ++number);
            }
            return candidate;
        }

        private static string AddSuffix(string name, int number)
        {
            int dot = name.LastIndexOf('.');
            string stem = name;
            string extension = string.Empty;
            if (dot > 0)
            {
                stem = name[..dot];
                extension = name[dot..];
            }
            string suffix = string.Create(CultureInfo.InvariantCulture, $" ({number})");
            while (Encoding.UTF8.GetByteCount(stem + suffix + extension) > NameValidator.MaxSegmentBytes)
            {
                if (stem.Length > 0)
                {
                    stem = RemoveLastTextElement(stem);
                }
                else
                {
                    extension = RemoveLastTextElement(extension);
                }
            }
            return (stem + suffix + extension).TrimStart();
        }

        private static string RemoveLastTextElement(string value)
        {
            int[] elements = StringInfo.ParseCombiningCharacters(value);
            return value[..elements[^1]];
        }
    }
}
