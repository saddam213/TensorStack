using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// The images and audio of a call to the StrixFlow library as buffers (sf_media): images as RGB8 pixels, audio as float PCM.
    /// The buffers stay pinned until disposed.
    /// </summary>
    internal sealed unsafe class MediaBuffers : IDisposable
    {
        private readonly List<MemoryHandle> _pins = new List<MemoryHandle>();
        private readonly List<NativeApi.Media> _media = new List<NativeApi.Media>();

        public int Count => _media.Count;


        /// <summary>
        /// Adds an image as RGB8 pixels.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <returns>The index of the buffer.</returns>
        public int AddImage(ImageTensor image)
        {
            var pixels = WritePixels(image);
            var pin = new Memory<byte>(pixels).Pin();
            _pins.Add(pin);
            _media.Add(new NativeApi.Media { Kind = NativeApi.MediaRgb8, Data = pin.Pointer, Width = image.Width, Height = image.Height });
            return _media.Count - 1;
        }


        /// <summary>
        /// Adds audio as float PCM, the samples are pinned where they are, not copied.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <returns>The index of the buffer.</returns>
        public int AddAudio(AudioTensor audio)
        {
            return AddAudio(audio.Memory, audio.Channels, audio.SampleRate);
        }


        /// <summary>
        /// Adds audio as float PCM, the samples are pinned where they are, not copied.
        /// </summary>
        /// <param name="samples">The samples, interleaved.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The index of the buffer.</returns>
        public int AddAudio(ReadOnlyMemory<float> samples, int channels, int sampleRate)
        {
            if (channels <= 0 || samples.Length < channels)
                throw new ArgumentException("The audio has no samples.", nameof(samples));

            var pin = samples.Pin();
            _pins.Add(pin);
            _media.Add(new NativeApi.Media { Kind = NativeApi.MediaPcm, Data = pin.Pointer, Frames = samples.Length / channels, Channels = channels, SampleRate = sampleRate });
            return _media.Count - 1;
        }


        /// <summary>
        /// Gets the buffers in the order they were added, to pass to the library while this instance is not disposed.
        /// </summary>
        public NativeApi.Media[] ToArray()
        {
            return _media.ToArray();
        }


        /// <summary>
        /// Releases the pinned buffers.
        /// </summary>
        public void Dispose()
        {
            foreach (var pin in _pins)
                pin.Dispose();

            _pins.Clear();
            _media.Clear();
        }


        /// <summary>
        /// Writes an image as interleaved RGB bytes, row by row, the alpha channel is dropped.
        /// </summary>
        /// <param name="image">The image.</param>
        public static byte[] WritePixels(ImageTensor image)
        {
            var width = image.Width;
            var height = image.Height;
            var channelSize = width * height;
            var pixels = new byte[checked(channelSize * 3)];
            var source = image.Memory;
            Parallel.For(0, height, y =>
            {
                var span = source.Span;
                var destination = pixels.AsSpan(y * width * 3, width * 3);
                var rowStart = y * width;
                for (int x = 0; x < width; x++)
                {
                    destination[x * 3] = span[rowStart + x].DenormalizeToByte();
                    destination[x * 3 + 1] = span[channelSize + rowStart + x].DenormalizeToByte();
                    destination[x * 3 + 2] = span[channelSize * 2 + rowStart + x].DenormalizeToByte();
                }
            });
            return pixels;
        }
    }
}
