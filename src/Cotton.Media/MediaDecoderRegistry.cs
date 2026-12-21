// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Containers.Ac3;
using Mediana.Containers.Adts;
using Mediana.Containers.Aiff;
using Mediana.Containers.Avi;
using Mediana.Containers.Flac;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp3;
using Mediana.Containers.Mp4;
using Mediana.Containers.Ogg;
using Mediana.Containers.Wave;
using Mediana.Core;
using Mediana.IO;

namespace Cotton.Media
{
    public static class MediaDecoderRegistry
    {
        private static readonly IContainerReaderFactory[] Containers =
        [
            new AviReaderFactory(new() { ValidationMode = MediaValidationMode.Compatible }),
            new MatroskaReaderFactory(),
            new Mp4ReaderFactory(new Mp4ReadOptions { TimestampMode = Mp4TimestampMode.LinearMovie }),
            new OggReaderFactory(new() { ValidationMode = MediaValidationMode.Compatible }),
            new WaveReaderFactory(), new AiffReaderFactory(), new Mp3ReaderFactory(),
            new FlacReaderFactory(), new AdtsReaderFactory(), new Ac3ReaderFactory(),
        ];

        public static async ValueTask<IContainerReaderFactory> IdentifyContainerAsync(IRandomAccessByteSource source, CancellationToken cancellationToken)
        {
            int maximum = Containers.Max(factory => factory.ProbeLength);
            byte[] prefix = new byte[(int)Math.Min(maximum, source.Length ?? maximum)];
            await source.ReadExactlyAtAsync(0, prefix, cancellationToken);
            IContainerReaderFactory[] matches = Containers.Where(candidate => candidate.CanRead(prefix)).ToArray();
            if (matches.Length != 1)
            {
                throw new NotSupportedException("HLS requires one matching container reader.");
            }
            return matches[0];
        }

        public static MediaEngineBuilder CreateBuilder()
        {
            MediaEngineBuilder builder = new();
            foreach (IContainerReaderFactory factory in Containers)
            {
                builder.AddContainer(factory);
            }
            return builder.AddAudioVideoDecoders();
        }
    }
}
