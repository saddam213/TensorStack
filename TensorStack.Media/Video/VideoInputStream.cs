// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Audio;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.Media.Audio;

namespace TensorStack.Media.Video
{
    public class VideoInputStream : VideoInputStreamBase
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="VideoInputStream"/> class.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="videoCodec">The video codec.</param>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        public VideoInputStream(string filename)
            : this(VideoManager.LoadVideoInfo(filename)) { }

        /// <summary>
        /// Initializes a new instance of the <see cref="VideoInputStream"/> class.
        /// </summary>
        /// <param name="videoInfo">The video information.</param>
        private VideoInputStream(VideoInfo videoInfo)
            : base(videoInfo) { }


        /// <summary>
        /// Gets the VideoFrame stream.
        /// </summary>
        /// <param name="widthOverride">The width.</param>
        /// <param name="heightOverride">The height.</param>
        /// <param name="frameRateOverride">The frame rate.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>IAsyncEnumerable&lt;ImageFrame&gt;.</returns>
        public IAsyncEnumerable<VideoFrame> GetAsync(int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, CancellationToken cancellationToken = default)
        {
            return VideoManager.ReadStreamAsync(SourceFile, frameRateOverride, widthOverride, heightOverride, resizeMode, cancellationToken: cancellationToken);
        }


        /// <summary>
        /// Gets a frame at the specified index position.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <param name="widthOverride">The width override.</param>
        /// <param name="heightOverride">The height override.</param>
        /// <param name="frameRateOverride">The frame rate override.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public ValueTask<VideoFrame> GetFrameAsync(int index, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, CancellationToken cancellationToken = default)
        {
            return VideoManager.ReadStreamAsync(SourceFile, frameRateOverride, widthOverride, heightOverride, resizeMode, index, index + 1, cancellationToken: cancellationToken).FirstOrDefaultAsync(CancellationToken.None);
        }


        /// <summary>
        /// Gets a range of frames from the specified start and end indexes.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <param name="count">The count.</param>
        /// <param name="widthOverride">The width override.</param>
        /// <param name="heightOverride">The height override.</param>
        /// <param name="frameRateOverride">The frame rate override.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public IAsyncEnumerable<VideoFrame> GetFramesAsync(int index, int count, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, CancellationToken cancellationToken = default)
        {
            return VideoManager.ReadStreamAsync(SourceFile, frameRateOverride, widthOverride, heightOverride, resizeMode, index, index + count, cancellationToken: cancellationToken);
        }


        /// <summary>
        /// Reads the frames into a VideoSequence, optionally with the audio track trimmed to the frames read.
        /// </summary>
        /// <param name="widthOverride">The width override.</param>
        /// <param name="heightOverride">The height override.</param>
        /// <param name="frameRateOverride">The frame rate override.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <param name="maxFrames">The maximum frames to read, null or zero for all.</param>
        /// <param name="includeAudio">if set to <c>true</c> include the audio track, if the video has one.</param>
        /// <param name="audioSampleRate">The audio sample rate, null or zero for the source rate.</param>
        /// <param name="audioChannels">The audio channels, null or zero for the source channels.</param>
        /// <param name="progress">Reports the number of frames read.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">Failed to read video frames.</exception>
        public async Task<VideoSequence> GetSequenceAsync(int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, int? maxFrames = default, bool includeAudio = false, int? audioSampleRate = default, int? audioChannels = default, IProgress<int> progress = default, CancellationToken cancellationToken = default)
        {
            // Frames
            var frames = new List<ImageTensor>();
            var frameRate = frameRateOverride ?? FrameRate;
            await foreach (var videoFrame in GetAsync(widthOverride, heightOverride, frameRateOverride, resizeMode, cancellationToken))
            {
                frames.Add(videoFrame.Frame);
                progress?.Report(frames.Count);
                if (maxFrames > 0 && frames.Count >= maxFrames.Value)
                    break;
            }

            if (frames.Count == 0)
                throw new Exception("Failed to read video frames.");

            // Audio, only the length of the frames read is decoded
            var audio = default(AudioTensor);
            if (includeAudio && HasAudio)
            {
                var sampleRate = audioSampleRate > 0 ? audioSampleRate.Value : Audio.SampleRate;
                var channels = audioChannels > 0 ? audioChannels.Value : Audio.Channels;
                var duration = TimeSpan.FromSeconds(frames.Count / frameRate);
                var audioTensor = await AudioManager.ReadTensorAsync(SourceFile, sampleRate, channels, duration, cancellationToken);
                audio = audioTensor.GetSequence(0, (float)duration.TotalSeconds);
            }

            // Result
            return new VideoSequence([.. frames], frameRate, audio);
        }


        /// <summary>
        /// Creates a clip of the video as a new video file: a run of its frames at a frame rate, cut from an area of the picture and scaled to a size.
        /// The clip has exactly the frames asked for, the audio of the same time is added in the same pass.
        /// </summary>
        /// <param name="outputFile">The output file.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="progress">Reports the number of frames written.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The clip.</returns>
        /// <exception cref="System.Exception">Failed to read video frames.</exception>
        public async Task<VideoInputStream> CreateClipAsync(string outputFile, VideoClip clip, IProgress<int> progress = default, CancellationToken cancellationToken = default)
        {
            await VideoManager.WriteClipAsync(this, outputFile, clip, progress, cancellationToken);
            return await CreateAsync(outputFile);
        }


        /// <summary>
        /// Processes every frame to a new video file with buffered read, process and write, the audio track is added in the same pass.
        /// </summary>
        /// <param name="outputFile">The output file.</param>
        /// <param name="frameProcessor">The frame processor.</param>
        /// <param name="includeAudio">if set to <c>true</c> include the audio track, if the video has one.</param>
        /// <param name="readBuffer">The read buffer frame count.</param>
        /// <param name="writeBuffer">The write buffer frame count.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The output video.</returns>
        public async Task<VideoInputStream> ProcessAsync(string outputFile, Func<VideoFrame, Task<VideoFrame>> frameProcessor, bool includeAudio = true, int readBuffer = 16, int writeBuffer = 16, CancellationToken cancellationToken = default)
        {
            var videoFrames = GetAsync(cancellationToken: cancellationToken);
            var audioSourceFile = includeAudio && HasAudio ? SourceFile : null;
            await VideoManager.WriteVideoStreamAsync(outputFile, videoFrames, frameProcessor, readBuffer, writeBuffer, audioSourceFile: audioSourceFile, cancellationToken: cancellationToken);
            return await CreateAsync(outputFile);
        }


        /// <summary>
        /// Adds the audio track of the source to this video, replacing any audio it has, the file is updated in place.
        /// </summary>
        /// <param name="audioSourceFile">The audio or video file to take the audio from.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The updated video.</returns>
        public async Task<VideoInputStream> AddAudioAsync(string audioSourceFile, CancellationToken cancellationToken = default)
        {
            await AudioManager.AddAudioAsync(SourceFile, audioSourceFile, cancellationToken);
            return await CreateAsync(SourceFile);
        }


        /// <summary>
        /// Mixes the AudioTimeline and adds it to this video, replacing any audio it has, the file is updated in place.
        /// </summary>
        /// <param name="audioTimeline">The audio timeline.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The updated video.</returns>
        public async Task<VideoInputStream> AddAudioAsync(AudioTimeline audioTimeline, CancellationToken cancellationToken = default)
        {
            await AudioManager.AddAudioAsync(SourceFile, audioTimeline, cancellationToken);
            return await CreateAsync(SourceFile);
        }


        /// <summary>
        /// Move a VideoInputStream asynchronously
        /// </summary>
        /// <param name="videoStream">The video stream.</param>
        /// <param name="newFilename">The new filename.</param>
        /// <returns>A Task&lt;VideoInputStream&gt; representing the asynchronous operation.</returns>
        /// <exception cref="System.Exception">Source video not found</exception>
        /// <exception cref="System.Exception">Destination video already exists</exception>
        public async Task<VideoInputStream> MoveAsync(string newFilename, bool overwrite = true)
        {
            if (!File.Exists(SourceFile))
                throw new Exception("Source video not found");

            File.Move(SourceFile, newFilename, overwrite);
            return await CreateAsync(newFilename);
        }


        /// <summary>
        /// Copy a VideoInputStream asynchronously
        /// </summary>
        /// <param name="videoStream">The video stream.</param>
        /// <param name="newFilename">The new filename.</param>
        /// <returns>A Task&lt;VideoInputStream&gt; representing the asynchronous operation.</returns>
        /// <exception cref="System.Exception">Source video not found</exception>
        /// <exception cref="System.Exception">Destination video already exists</exception>
        public async Task<VideoInputStream> CopyAsync(string newFilename, bool overwrite = true)
        {
            if (!File.Exists(SourceFile))
                throw new Exception("Source video not found");

            File.Copy(SourceFile, newFilename, overwrite);
            return await CreateAsync(newFilename);
        }


        /// <summary>
        /// Create a VideoInputStream asynchronously
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="videoCodec">The video codec.</param>
        /// <returns>A Task&lt;VideoInputStream&gt; representing the asynchronous operation.</returns>
        public static async Task<VideoInputStream> CreateAsync(string filename)
        {
            var videoInfo = await VideoManager.LoadVideoInfoAsync(filename);
            return new VideoInputStream(videoInfo);
        }
    }
}
