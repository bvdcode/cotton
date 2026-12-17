// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    internal class HlsPacketInput(HlsByteSource source, ContainerSession session, IIndexedPacketTimingReader container,
        MediaBufferAllocator allocator) : HlsIndexedInput(source, session, allocator)
    {
        private AudioFormat? _audioFormat;

        public ContainerSession Session { get; } = session;
        public IIndexedPacketTimingReader Container { get; } = container;

        public async ValueTask<(int StreamIndex, AudioFormat? Format)?> GetAudioAsync(
            MediaEngine engine, CancellationToken cancellationToken)
        {
            EncodedStreamInfo? audio = Container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
            if (audio is null || Container.GetPacketCount(audio.StreamIndex) == 0)
            {
                return null;
            }
            if (HlsCopyPlan.CanCopyAudio(audio, Container))
            {
                return (audio.StreamIndex, null);
            }

            if (_audioFormat is not null)
            {
                return (audio.StreamIndex, _audioFormat);
            }

            await using AudioSession session = engine.OpenAudio(new BorrowedContainerReader(Container), Allocator,
                audio.StreamIndex, cancellationToken: cancellationToken);
            using AudioFrame first = await session.ReadFrameAsync(cancellationToken)
                ?? throw new InvalidDataException("The audio track contains no decoded samples.");
            _audioFormat = first.Format;
            return (audio.StreamIndex, _audioFormat);
        }

        public override async ValueTask<HlsCopyPlan?> GetCopyAsync(MediaEngine engine, ILogger? logger, CancellationToken token) =>
            Copy ??= await HlsCopyPlan.TryCreateAsync(Container, engine, Allocator, logger, token);
    }
}
