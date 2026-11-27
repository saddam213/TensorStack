// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// A clip of a video: a run of its frames at a frame rate, cut from an area of the picture and scaled to a size.
    /// The clip plays at the speed of the video, frames are dropped or repeated to make the frame rate.
    /// </summary>
    public sealed record VideoClip
    {
        /// <summary>
        /// Gets the frame of the video the clip starts at.
        /// </summary>
        public int StartFrame { get; init; }

        /// <summary>
        /// Gets the exact number of frames of the clip, zero for the frames from the start frame to the end of the video.
        /// The last frame of the video is repeated when the clip runs past it.
        /// </summary>
        public int FrameCount { get; init; }

        /// <summary>
        /// Gets the frame rate of the clip, zero for the frame rate of the video.
        /// </summary>
        public float FrameRate { get; init; }
        public int CropX { get; init; }
        public int CropY { get; init; }

        /// <summary>
        /// Gets the width of the area of the picture the clip is cut from, zero for the whole picture.
        /// </summary>
        public int CropWidth { get; init; }

        /// <summary>
        /// Gets the height of the area of the picture the clip is cut from, zero for the whole picture.
        /// </summary>
        public int CropHeight { get; init; }

        /// <summary>
        /// Gets the width of the clip, the area is scaled to it, zero for the width of the area.
        /// </summary>
        public int Width { get; init; }

        /// <summary>
        /// Gets the height of the clip, the area is scaled to it, zero for the height of the area.
        /// </summary>
        public int Height { get; init; }

        /// <summary>
        /// Gets a value indicating whether the audio of the video is kept, cut to the time of the clip.
        /// </summary>
        public bool IsAudioEnabled { get; init; } = true;


        /// <summary>
        /// Gets the frame rate of the clip of a video.
        /// </summary>
        /// <param name="sourceFrameRate">The frame rate of the video.</param>
        public float GetFrameRate(float sourceFrameRate)
        {
            return FrameRate > 0 ? FrameRate : sourceFrameRate;
        }


        /// <summary>
        /// Gets the number of frames of the clip of a video.
        /// </summary>
        /// <param name="sourceFrameRate">The frame rate of the video.</param>
        /// <param name="sourceFrameCount">The frame count of the video.</param>
        public int GetFrameCount(float sourceFrameRate, int sourceFrameCount)
        {
            if (FrameCount > 0)
                return FrameCount;

            // The frames from the start frame to the end of the video, at the frame rate of the clip
            var sourceFrames = Math.Max(1, sourceFrameCount - Math.Clamp(StartFrame, 0, Math.Max(0, sourceFrameCount - 1)));
            return Math.Max(1, (int)Math.Round(sourceFrames / GetFrameStep(sourceFrameRate), MidpointRounding.AwayFromZero));
        }


        /// <summary>
        /// Gets the frame of the video a frame of the clip is taken from, the frame closest to its time.
        /// </summary>
        /// <param name="clipFrame">The frame of the clip, from zero.</param>
        /// <param name="sourceFrameRate">The frame rate of the video.</param>
        /// <param name="sourceFrameCount">The frame count of the video.</param>
        public int GetSourceFrame(int clipFrame, float sourceFrameRate, int sourceFrameCount)
        {
            // Rounded away from zero, a half frame step rounded to even takes frames at an uneven pace
            var sourceFrame = StartFrame + (long)Math.Round(clipFrame * GetFrameStep(sourceFrameRate), MidpointRounding.AwayFromZero);
            return (int)Math.Clamp(sourceFrame, 0, Math.Max(0, sourceFrameCount - 1));
        }


        /// <summary>
        /// Gets the area of the picture the clip is cut from, kept inside the picture.
        /// </summary>
        /// <param name="sourceWidth">The width of the video.</param>
        /// <param name="sourceHeight">The height of the video.</param>
        public (int X, int Y, int Width, int Height) GetCropArea(int sourceWidth, int sourceHeight)
        {
            if (CropWidth <= 0 || CropHeight <= 0)
                return (0, 0, sourceWidth, sourceHeight);

            var x = Math.Clamp(CropX, 0, Math.Max(0, sourceWidth - 1));
            var y = Math.Clamp(CropY, 0, Math.Max(0, sourceHeight - 1));
            return (x, y, Math.Clamp(CropWidth, 1, Math.Max(1, sourceWidth - x)), Math.Clamp(CropHeight, 1, Math.Max(1, sourceHeight - y)));
        }


        /// <summary>
        /// Gets the size of the frames of the clip of a video, a size with only a width or a height keeps the shape of the area.
        /// </summary>
        /// <param name="sourceWidth">The width of the video.</param>
        /// <param name="sourceHeight">The height of the video.</param>
        public (int Width, int Height) GetSize(int sourceWidth, int sourceHeight)
        {
            var area = GetCropArea(sourceWidth, sourceHeight);
            if (Width > 0 && Height > 0)
                return (Width, Height);
            if (Width > 0)
                return (Width, Math.Max(1, (int)Math.Round((double)area.Height * Width / area.Width)));
            if (Height > 0)
                return (Math.Max(1, (int)Math.Round((double)area.Width * Height / area.Height)), Height);

            return (area.Width, area.Height);
        }


        /// <summary>
        /// Gets the frames of the video for each frame of the clip.
        /// </summary>
        /// <param name="sourceFrameRate">The frame rate of the video.</param>
        private double GetFrameStep(float sourceFrameRate)
        {
            return (double)sourceFrameRate / GetFrameRate(sourceFrameRate);
        }
    }
}
