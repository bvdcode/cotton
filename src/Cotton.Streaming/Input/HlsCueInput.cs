// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;
using Microsoft.Extensions.Logging;

namespace Cotton.Streaming
{
    internal class HlsCueInput(HlsByteSource source, IContainerCueIndex index, MediaBufferAllocator allocator,
        HlsCopyPlan copy) : HlsIndexedInput(source, index, allocator, copy)
    {
        public static async Task<HlsCueInput?> TryOpenAsync(HlsByteSource source, MediaBufferAllocator allocator,
            MediaEngine engine, ILogger? logger, CancellationToken token)
        {
            IContainerCueIndex? cues = null;
            try
            {
                cues = await MatroskaReader.OpenCueIndexAsync(source, allocator, videoStreamIndex: 0, cancellationToken: token);
                if (!HlsCopyPlan.CanCopyVideo(cues.Streams[cues.VideoStreamIndex]))
                {
                    return null;
                }

                EncodedStreamInfo? audio = cues.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Audio);
                HlsVodOptions options = HlsCopyPlan.Options(engine, cues.VideoStreamIndex, audio);
                HlsDeferredVodPlan schedule = await HlsVodPlanner.CreateDeferredAsync(cues, allocator, options, token);
                HlsSegmentSizeCheck check = await schedule.CheckSegmentSizesAsync(cancellationToken: token);
                if (check.Status is not (HlsSegmentSizeStatus.Verified or HlsSegmentSizeStatus.Estimated))
                {
                    logger?.LogDebug("Cannot copy HLS segment {Segment} from cues: {Reason}", check.SegmentNumber, check.Reason);
                    return null;
                }

                MediaTimeRange[] windows = schedule.Windows.Select(w => new MediaTimeRange(w.Start, w.End)).ToArray();
                HlsCopyPlan copy = HlsCopyPlan.Create(schedule, options, windows, schedule.AudioEncoding, token);
                HlsCueInput result = new(source, cues, allocator, copy);
                cues = null;
                return result;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
            {
                logger?.LogDebug(ex, "Matroska cues cannot be used for HLS copy. Planning from packet timings.");
                return null;
            }
            finally
            {
                if (cues is not null)
                {
                    await cues.DisposeAsync();
                }
            }
        }
    }
}
