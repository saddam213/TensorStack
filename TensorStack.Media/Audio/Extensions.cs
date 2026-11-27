using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Audio
{
    public static class Extensions
    {
        /// <summary>
        /// Saves the Audio to file.
        /// </summary>
        /// <param name="audioStream">The audio stream.</param>
        /// <param name="audioFile">The audio file.</param>
        /// <param name="sampleRateOverride">The sample rate override.</param>
        /// <param name="channelsOverride">The channels override.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public static Task SaveAsync(this AudioInputStream audioStream, string audioFile, float? sampleRateOverride = default, int? channelsOverride = default, CancellationToken cancellationToken = default)
        {
            return AudioManager.SaveAudioStreamAsync(audioFile, audioStream, sampleRateOverride, channelsOverride, cancellationToken);
        }


        /// <summary>
        /// Saves the audio to file asynchronously.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task SaveAsync(this AudioTensor audioTensor, string filename, CancellationToken cancellationToken = default)
        {
            await AudioManager.WriteAudioAsync(filename, audioTensor, cancellationToken);
        }


        /// <summary>
        /// Creates a clip of the audio (in-memory): a section of it, converted to a sample rate and a number of channels.
        /// A clip of an exact length that runs past the end of the audio is filled with silence.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="clip">The clip.</param>
        /// <exception cref="System.ArgumentOutOfRangeException">The clip starts after the audio ends.</exception>
        public static AudioTensor GetClip(this AudioTensor audioTensor, AudioClip clip)
        {
            return AudioManager.ReadClip(audioTensor, clip);
        }


        /// <summary>
        /// Gets the levels of the audio (in-memory): the peak of each part of the audio, a number of parts for each second.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="levelsPerSecond">The levels for each second of audio.</param>
        /// <returns>The levels, each from 0 to 1.</returns>
        public static float[] GetLevels(this AudioTensor audioTensor, int levelsPerSecond = 100)
        {
            return AudioManager.ReadLevels(audioTensor, levelsPerSecond);
        }


        /// <summary>
        /// Resamples the audio to the sample rate, every channel is resampled.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="sampleRate">The target sample rate.</param>
        /// <returns>The resampled audio, the same instance when the sample rate already matches.</returns>
        public static AudioTensor Resample(this AudioTensor audioTensor, int sampleRate)
        {
            if (audioTensor.SampleRate == sampleRate)
                return audioTensor;

            if (audioTensor.Channels == 1)
                return new AudioTensor(AudioResampler.Resample(audioTensor.Span, audioTensor.SampleRate, sampleRate), 1, sampleRate);

            var channels = audioTensor.Channels;
            var sampleCount = AudioResampler.GetSampleCount(audioTensor.Samples, audioTensor.SampleRate, sampleRate);
            var samples = new float[channels * sampleCount];
            for (int channel = 0; channel < channels; channel++)
            {
                var channelSamples = AudioResampler.Resample(audioTensor.GetChannel(channel), audioTensor.SampleRate, sampleRate);
                for (int i = 0; i < sampleCount; i++)
                {
                    samples[i * channels + channel] = channelSamples[i];
                }
            }
            return new AudioTensor(samples, channels, sampleRate);
        }
    }
}
