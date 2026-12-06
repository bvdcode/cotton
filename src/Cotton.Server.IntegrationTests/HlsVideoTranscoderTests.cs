// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Cotton.Previews;
using Cotton.Server.Services;
using Mediana;
using Mediana.Containers.MpegTs;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Cotton.Server.IntegrationTests
{
    public class HlsVideoTranscoderTests
    {
        [TestCase(0)]
        [TestCase(1)]
        public async Task H264InAvi_TranscodesAnIndependentSegment(int index)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hls-h264.avi");
            VideoTranscoder transcoder = new();
            CancellationToken token = TestContext.CurrentContext.CancellationToken;

            await using HlsIndexedInput input = await transcoder.OpenInputAsync(
                new HlsByteSource(File.OpenRead(path)), token);
            HlsVideoPlan plan = await transcoder.PlanAsync(input, token);
            Assert.That(plan.Segments, Has.Count.EqualTo(3));
            MediaTimeRange interval = plan.Segments[index];
            TimeBase seconds = new(1, 1);
            Assert.That(interval.Start, Is.EqualTo(new MediaTimestamp(index * 6, seconds)));
            Assert.That(interval.End, Is.EqualTo(new MediaTimestamp((index + 1) * 6, seconds)));

            byte[] segment = await transcoder.TranscodeSegmentAsync(input, plan, index, HlsRendition.Source, token);
            await using RandomAccessStreamByteSource output = new(new MemoryStream(segment, writable: false));
            MediaEngine engine = MediaDecoderRegistry.CreateBuilder()
                .AddContainer(new MpegTsReaderFactory()).Build();
            await using VideoSession video = await engine.OpenVideoAsync(output, cancellationToken: token);

            int frames = 0;
            while (await video.ReadFrameAsync(token) is VideoFrame frame)
            {
                frame.Dispose();
                frames++;
            }

            Assert.That(frames, Is.EqualTo(48));
        }
    }
}
