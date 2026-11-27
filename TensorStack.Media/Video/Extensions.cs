using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;

namespace TensorStack.Media.Video
{
    public static class Extensions
    {
        /// <summary>
        /// Creates a clip of the video (in-memory): a run of its frames at a frame rate, cut from an area of the picture and scaled to a size.
        /// The clip has exactly the frames asked for, the audio is cut to the time of the clip.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="progress">Reports the number of frames created.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static Task<VideoSequence> GetClipAsync(this VideoSequence video, VideoClip clip, IProgress<int> progress = default, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => VideoManager.ReadClip(video, clip, progress, cancellationToken), cancellationToken);
        }


        /// <summary>
        /// Saves the video frames to file, H.264 with the first encoder that works (hardware first), the audio track is added in the same pass.
        /// </summary>
        /// <param name="videoFrames">The video frames, every frame must be the same size.</param>
        /// <param name="videoFile">The video file.</param>
        /// <param name="widthOverride">The output width, the frames are scaled.</param>
        /// <param name="heightOverride">The output height, the frames are scaled.</param>
        /// <param name="frameRateOverride">The frame rate, null for the frame rate of the first frame.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio track from, fitted to the video length, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static Task SaveAsync(this IAsyncEnumerable<VideoFrame> videoFrames, string videoFile, int? widthOverride = null, int? heightOverride = null, float? frameRateOverride = null, string audioSourceFile = null, CancellationToken cancellationToken = default)
        {
            return VideoManager.WriteVideoStreamAsync(videoFile, videoFrames, widthOverride, heightOverride, frameRateOverride, audioSourceFile, cancellationToken);
        }
    }
}
