// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;

namespace Cotton.Previews.Tests
{
    public class MultiStreamMetadataTests
    {
        [TestCase(VideoChromaSampling.Sampling411, 8, "yuv411p")]
        [TestCase(VideoChromaSampling.Sampling440, 8, "yuv440p")]
        [TestCase(VideoChromaSampling.Sampling440, 10, "yuv440p10")]
        public void GetPixelFormat_PreservesChromaSamplingAndDepth(VideoChromaSampling sampling, int depth, string expected)
        {
            VideoStreamConfiguration configuration = new(96, 64, sampling, depth, depth);
            Assert.That(MediaMetadataReader.GetPixelFormat(configuration), Is.EqualTo(expected));
        }

        [Test]
        public async Task ReadAsync_Ffv1_ExtractsDimensionsAndPixelFormat()
        {
            await using FileStream stream = OpenFixture("ffv1.mkv");
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, TestContext.CurrentContext.CancellationToken);
            Assert.Multiple(() =>
            {
                Assert.That(metadata.VideoCodec, Is.EqualTo("ffv1"));
                Assert.That((metadata.Width, metadata.Height), Is.EqualTo((96, 64)));
                Assert.That(metadata.Properties.GetValueOrDefault("media.streams.0.pix_fmt"), Is.EqualTo("yuv420p"));
            });
        }

        [TestCase("av1.mkv", 64, 48)]
        [TestCase("dv.avi", 720, 576)]
        [TestCase("mpeg4.mp4", 64, 48)]
        [TestCase("msmpeg4v3.avi", 64, 48)]
        [TestCase("wmv2.avi", 64, 48)]
        public async Task ReadAsync_ExtractsFrameDimensions(string fixture, int width, int height)
        {
            await using FileStream stream = OpenFixture(fixture);
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, TestContext.CurrentContext.CancellationToken);

            Assert.That((metadata.Width, metadata.Height), Is.EqualTo((width, height)));
        }

        [Test]
        public async Task ReadAsync_VideoWithTwoAudioTracks_PreservesEveryTrack()
        {
            await using FileStream stream = OpenFixture("multiple-tracks.mkv");
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(metadata.Properties.GetValueOrDefault("media.streams.0.codec_name"), Is.EqualTo("h264"));
                Assert.That(metadata.Properties.GetValueOrDefault("media.streams.1.tags.language"), Is.EqualTo("eng"));
                Assert.That(metadata.Properties.GetValueOrDefault("media.streams.2.tags.language"), Is.EqualTo("fra"));
                Assert.That(metadata.Properties.GetValueOrDefault("media.streams.2.sample_rate"), Is.EqualTo("8000"));
                Assert.That(metadata.Tags, Does.Not.ContainKey("custom_label"));
                Assert.That(stream.CanRead, Is.True);
            });
        }

        [TestCase("mulaw.wav", "pcm_mulaw")]
        [TestCase("ms-adpcm.wav", "adpcm_ms")]
        public async Task ReadAsync_CompressedWave_ReadsHeaderMetadata(string fixture, string codec)
        {
            await using FileStream stream = OpenFixture(fixture);
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(metadata.AudioCodec, Is.EqualTo(codec));
                Assert.That(metadata.Properties["media.streams.0.sample_rate"], Is.EqualTo("8000"));
                Assert.That(metadata.Properties["media.streams.0.channels"], Is.EqualTo("1"));
                Assert.That(metadata.DurationSeconds, Is.EqualTo(0.25));
            });
        }

        [Test]
        public async Task ReadAsync_Mp4DisplayMatrix_PreservesRotationDirection()
        {
            await using FileStream stream = OpenFixture("rotated-video.mp4");
            MediaMetadataInfo metadata = await MediaMetadataReader.ReadAsync(stream, CancellationToken.None);

            Assert.That(metadata.Properties.GetValueOrDefault("media.streams.0.side_data_list.0.rotation"), Is.EqualTo("90"));
        }

        private static FileStream OpenFixture(string name) =>
            File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Media", name));
    }
}
