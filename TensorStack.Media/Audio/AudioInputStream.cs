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
