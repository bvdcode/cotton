// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Codecs.Ac3;
using Mediana.Codecs.Alac;
using Mediana.Codecs.Av1;
using Mediana.Codecs.Dts;
using Mediana.Codecs.Dv;
using Mediana.Codecs.Flac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Hevc;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mp3;
using Mediana.Codecs.Mpeg4Visual;
using Mediana.Codecs.Opus;
using Mediana.Codecs.Pcm;
using Mediana.Codecs.ProRes;
using Mediana.Codecs.Theora;
using Mediana.Codecs.Vorbis;
using Mediana.Codecs.Vp8;
using Mediana.Codecs.Vp9;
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
using Mediana.Formats.Audio;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Cotton.Previews
{
    public static class MediaDecoderRegistry
    {
        private static readonly WaveCompressedAudioCodec[] WaveCodecs =
        [
            new(WaveCompressedAudioEncoding.ALaw), new(WaveCompressedAudioEncoding.MuLaw),
            new(WaveCompressedAudioEncoding.ImaAdpcm), new(WaveCompressedAudioEncoding.MicrosoftAdpcm),
        ];

        private static readonly IVideoDecoderFactory[] VideoDecoders =
        [
            new H264DecoderFactory(), new H264AnnexBDecoderFactory(), new HevcDecoderFactory(), new Mpeg4DecoderFactory(),
            new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Version3CodecId),
            new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Wmv2CodecId),
            new MjpegDecoderFactory(), new Vp8DecoderFactory(), new Vp9DecoderFactory(),
            new Av1DecoderFactory(), new ProResDecoderFactory(), new TheoraDecoderFactory(), new DvDecoderFactory(),
        ];

        private static readonly IAudioDecoderFactory[] AudioDecoders =
        [
            new AacDecoderFactory(), new PcmDecoderFactory(), new AiffPcmDecoderFactory(),
            new Mp2DecoderFactory(), new Mp3DecoderFactory(),
            new OpusDecoderFactory(), new VorbisDecoderFactory(), new FlacDecoderFactory(), new AlacDecoderFactory(),
            new Ac3DecoderFactory(), new Eac3DecoderFactory(), new DtsDecoderFactory(), .. WaveCodecs,
        ];

        private static readonly IContainerReaderFactory[] Containers =
        [
            new AviReaderFactory(), new MatroskaReaderFactory(),
            new Mp4ReaderFactory(new Mp4ReadOptions { TimestampMode = Mp4TimestampMode.LinearMovie }),
            new OggReaderFactory(), new WaveReaderFactory(), new AiffReaderFactory(), new Mp3ReaderFactory(),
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
            foreach (IVideoDecoderFactory decoder in VideoDecoders)
            {
                builder.AddVideoDecoder(decoder);
            }
            foreach (IAudioDecoderFactory decoder in AudioDecoders)
            {
                builder.AddAudioDecoder(decoder);
            }
            return builder;
        }

        internal static MediaEngine CreateMetadataEngine()
        {
            MediaEngineBuilder builder = CreateBuilder()
                .AddStreamMetadataReader(new PcmStreamMetadataReader())
                .AddStreamMetadataReader(new AiffPcmStreamMetadataReader())
                .AddStreamMetadataReader(new FlacStreamMetadataReader())
                .AddStreamMetadataReader(new AlacStreamMetadataReader())
                .AddStreamMetadataReader(new DtsStreamMetadataReader())
                .AddStreamMetadataReader(new ProResStreamMetadataReader())
                .AddStreamMetadataReader(new Mp3StreamMetadataReader())
                .AddStreamMetadataReader(new AacStreamMetadataReader())
                .AddStreamMetadataReader(new Ac3StreamMetadataReader())
                .AddStreamMetadataReader(new Eac3StreamMetadataReader())
                .AddStreamMetadataReader(new H264StreamMetadataReader())
                .AddStreamMetadataReader(new HevcStreamMetadataReader())
                .AddStreamMetadataReader(new Av1StreamMetadataReader())
                .AddStreamMetadataReader(new DvStreamMetadataReader())
                .AddStreamMetadataReader(new Mpeg4StreamMetadataReader())
                .AddStreamMetadataReader(new MicrosoftMpeg4StreamMetadataReader(MicrosoftMpeg4Configuration.Version3CodecId))
                .AddStreamMetadataReader(new MicrosoftMpeg4StreamMetadataReader(MicrosoftMpeg4Configuration.Wmv2CodecId))
                .AddStreamMetadataReader(new MjpegStreamMetadataReader())
                .AddStreamMetadataReader(new Vp9StreamMetadataReader());

            foreach (WaveCompressedAudioCodec codec in WaveCodecs)
            {
                builder.AddStreamMetadataReader(codec);
            }
            return builder.Build();
        }

        public static IAudioDecoderFactory? FindAudioDecoder(EncodedStreamInfo stream) =>
            AudioDecoders.FirstOrDefault(decoder => Supports(decoder, stream));

        public static bool SupportsDecoding(EncodedStreamInfo stream) => stream.Kind switch
        {
            MediaKind.Video => VideoDecoders.Any(decoder => Supports(decoder, stream)),
            MediaKind.Audio => FindAudioDecoder(stream) is not null,
            MediaKind.Subtitle or MediaKind.Data => false,
            _ => throw new ArgumentOutOfRangeException(nameof(stream)),
        };

        private static bool Supports<TFrame>(IDecoderFactory<TFrame> decoder, EncodedStreamInfo stream)
            where TFrame : class, IDisposable =>
            decoder.CodecId == stream.CodecId && decoder.GetUnsupportedReason(stream) is null;
    }
}
