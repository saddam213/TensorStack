using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using TensorStack.Common.Tensor;

namespace TensorStack.AudioCpp.Native
{
    /// <summary>
    /// Writes audio to WAV files for audio.cpp options that take a file path (e.g. ACE-Step reference_audio).
    /// </summary>
    internal static class WaveFile
    {
        private const short FormatFloat = 3;
        private const short BitsPerSample = 32;
        private const int HeaderSize = 44;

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
                WriteFloat32(fileName, audio);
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


        /// <summary>
        /// Writes the audio to a 32-bit float WAV file.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="audio">The audio, interleaved samples.</param>
        internal static void WriteFloat32(string fileName, AudioTensor audio)
        {
            var channels = (short)audio.Channels;
            var blockAlign = (short)(channels * BitsPerSample / 8);
            var dataSize = audio.Samples * blockAlign;
            using (var stream = new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var writer = new BinaryWriter(stream, Encoding.ASCII))
                {
                    writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                    writer.Write(HeaderSize - 8 + dataSize);
                    writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                    writer.Write(Encoding.ASCII.GetBytes("fmt "));
                    writer.Write(16);
                    writer.Write(FormatFloat);
                    writer.Write(channels);
                    writer.Write(audio.SampleRate);
                    writer.Write(audio.SampleRate * blockAlign);
                    writer.Write(blockAlign);
                    writer.Write(BitsPerSample);
                    writer.Write(Encoding.ASCII.GetBytes("data"));
                    writer.Write(dataSize);
                    writer.Write(MemoryMarshal.AsBytes(audio.Span[..(audio.Samples * channels)]));
                }
            }
        }
    }
}
