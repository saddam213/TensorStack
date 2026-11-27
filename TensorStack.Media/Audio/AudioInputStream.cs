// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Audio;

namespace TensorStack.Media.Audio
{
    public class AudioInputStream : AudioInputStreamBase
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AudioInputStream"/> class.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <exception cref="System.Exception">Failed to open audio file.</exception>
        public AudioInputStream(string filename)
            : this(AudioManager.LoadInfo(filename) ?? throw CreateOpenException(filename)) { }

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioInputStream"/> class.
        /// </summary>
        /// <param name="audioInfo">The audio information.</param>
        private AudioInputStream(AudioInfo audioInfo)
            : base(audioInfo) { }


        /// <summary>
        /// Loads the audio as an AudioInput.
        /// </summary>
        /// <param name="sampleRate">The sample rate to convert to, null or zero for the source sample rate.</param>
        /// <param name="channels">The channels to convert to, null or zero for the source channels.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<AudioInput> GetAsync(int? sampleRate = default, int? channels = default, CancellationToken cancellationToken = default)
        {
            var targetSampleRate = sampleRate > 0 ? sampleRate.Value : SampleRate;
            var targetChannels = channels > 0 ? channels.Value : Channels;
            return new AudioInput(await AudioManager.LoadTensorAsync(SourceFile, targetSampleRate, targetChannels, cancellationToken));
        }


        /// <summary>
        /// Creates a clip of the audio as a new audio file: a section of it, converted to a sample rate and a number of channels.
        /// A clip of an exact length that runs past the end of the audio is filled with silence.
        /// </summary>
        /// <param name="outputFile">The output file.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The clip.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">The clip starts after the audio ends.</exception>
        public async Task<AudioInputStream> CreateClipAsync(string outputFile, AudioClip clip, CancellationToken cancellationToken = default)
        {
            await AudioManager.WriteClipAsync(this, outputFile, clip, cancellationToken);
            return await CreateAsync(outputFile);
        }


        /// <summary>
        /// Loads the levels of the audio: the peak of each part of the audio, a number of parts for each second.
        /// The audio is read as it is decoded and is never all in memory, so the levels of long audio can be loaded to draw it.
        /// </summary>
        /// <param name="levelsPerSecond">The levels for each second of audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The levels, each from 0 to 1.</returns>
        public Task<float[]> GetLevelsAsync(int levelsPerSecond = 100, CancellationToken cancellationToken = default)
        {
            return AudioManager.LoadLevelsAsync(SourceFile, levelsPerSecond, cancellationToken);
        }


        /// <summary>
        /// Move a AudioInputStream asynchronously
        /// </summary>
        /// <param name="newFilename">The new filename.</param>
        /// <param name="overwrite">if set to <c>true</c> overwrite destination.</param>
        public async Task<AudioInputStream> MoveAsync(string newFilename, bool overwrite = true)
        {
            if (!File.Exists(SourceFile))
                throw new Exception("Source audio not found");

            File.Move(SourceFile, newFilename, overwrite);
            return await CreateAsync(newFilename);
        }


        /// <summary>
        /// Copy a AudioInputStream asynchronously
        /// </summary>
        /// <param name="newFilename">The new filename.</param>
        /// <param name="overwrite">if set to <c>true</c> overwrite destination.</param>
        public async Task<AudioInputStream> CopyAsync(string newFilename, bool overwrite = true)
        {
            if (!File.Exists(SourceFile))
                throw new Exception("Source audio not found");

            File.Copy(SourceFile, newFilename, overwrite);
            return await CreateAsync(newFilename);
        }


        /// <summary>
        /// Create a AudioInputStream asynchronously
        /// </summary>
        /// <param name="filename">The filename.</param>
        public static async Task<AudioInputStream> CreateAsync(string filename)
        {
            return new AudioInputStream(await AudioManager.LoadInfoAsync(filename) ?? throw CreateOpenException(filename));
        }


        /// <summary>
        /// Creates the exception for a file with no audio stream, or one that can't be read.
        /// </summary>
        /// <param name="filename">The filename.</param>
        private static Exception CreateOpenException(string filename)
        {
            return new Exception($"Failed to open audio file, no audio found in '{Path.GetFileName(filename)}'.");
        }
    }
}
