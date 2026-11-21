using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Video;

namespace TensorStack.Media.Video
{
    public static class Extensions
    {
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
