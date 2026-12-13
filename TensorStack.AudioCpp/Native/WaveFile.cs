using System;
using System.IO;
using TensorStack.Common.Audio;
using TensorStack.Common.Tensor;

namespace TensorStack.AudioCpp.Native
{
    /// <summary>
    /// Writes audio to WAV files for audio.cpp options that take a file path (e.g. ACE-Step reference_audio).
    /// </summary>
    internal static class WaveFile
    {
        /// <summary>
        /// Writes the audio to a 32-bit float WAV file in the temporary directory.
        /// </summary>
        /// <param name="audio">The audio, interleaved samples.</param>
        /// <returns>The WAV file, null if there is no audio.</returns>
        internal static string WriteTempFile(AudioTensor audio)
        {
            if (audio == null || audio.Samples == 0)
                return default;

            var fileName = Path.Combine(Path.GetTempPath(), $"audiocpp_{Guid.NewGuid():N}.wav");
            try
            {
                WaveEncoder.Write(fileName, audio, WaveFormat.Float32);
                return fileName;
            }
            catch (Exception)
            {
                DeleteTempFile(fileName);
                throw;
            }
        }


        /// <summary>
        /// Deletes a WAV file written by <see cref="WriteTempFile"/>.
        /// </summary>
        /// <param name="fileName">The WAV file, null does nothing.</param>
        internal static void DeleteTempFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return;

            try
            {
                File.Delete(fileName);
            }
            catch (IOException)
            {
                // The temporary file is left for the system to clean up
            }
            catch (UnauthorizedAccessException)
            {
                // The temporary file is left for the system to clean up
            }
        }

    }
}
