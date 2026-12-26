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
