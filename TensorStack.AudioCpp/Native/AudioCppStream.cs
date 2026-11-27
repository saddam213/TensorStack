using System;
using System.Text;
using TensorStack.Common.Tensor;

namespace TensorStack.AudioCpp.Native
{
    /// <summary>
    /// A text stream on a streaming session, audio chunks are pushed in and the text decoded since the last chunk is returned.
    /// The native handles are not thread safe, calls must not overlap.
    /// </summary>
    internal sealed unsafe class AudioCppStream : IDisposable
    {
        private readonly AudioCppSessionSafeHandle _session;
        private readonly StringBuilder _transcript = new StringBuilder();
        private readonly StringBuilder _decoded = new StringBuilder();
        private readonly long _chunkSamples;
        private readonly double _chunkSeconds;
        private readonly double _maxChunkSeconds;
        private readonly int _sampleRate;
        private readonly int _channels;
        private readonly float[] _buffer;
        private nint _request;
        private int _bufferCount;
        private long _position;
        private bool _isFinished;

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioCppStream"/> class.
        /// </summary>
        /// <param name="session">The streaming session.</param>
        /// <param name="request">The native request, owned by the stream and freed when it is disposed.</param>
        /// <param name="sampleRate">The sample rate of the audio that will be pushed.</param>
        /// <param name="channels">The channels of the audio that will be pushed.</param>
        /// <param name="maxChunkSeconds">The longest chunk to push, zero to use the chunk size the model prefers.</param>
        public AudioCppStream(AudioCppSessionSafeHandle session, nint request, int sampleRate, int channels, double maxChunkSeconds = 0)
        {
            _session = session;
            _request = request;
            _maxChunkSeconds = maxChunkSeconds;
            _sampleRate = sampleRate;
            _channels = channels;
            try
            {
                NativeApi.ThrowIfFailed(NativeApi.audiocpp_stream_policy(_session.GetSession(), out var inputType, out _, out _chunkSamples, out _chunkSeconds), "stream policy");
                if (inputType != NativeApi.StreamInputType.AudioChunks)
                    throw new NotSupportedException($"audio.cpp '{_session.Task}' stream does not accept audio chunks.");

                NativeApi.ThrowIfFailed(NativeApi.audiocpp_stream_start(_session.GetSession(), _request), "stream start");
                _buffer = new float[GetChunkFrames() * _channels];
            }
            catch (Exception)
            {
                Dispose();
                throw;
            }
        }


        /// <summary>
        /// Pushes an audio chunk, the audio is buffered to the chunk size the model prefers.
        /// </summary>
        /// <param name="audio">The audio chunk, it must have the sample rate and channels the stream was created with.</param>
        /// <returns>The text decoded since the last push, empty if none.</returns>
        public string Push(AudioTensor audio)
        {
            if (_isFinished)
                throw new InvalidOperationException("audio.cpp stream is finished.");

            if (audio.SampleRate != _sampleRate || audio.Channels != _channels)
                throw new ArgumentException($"audio.cpp stream audio changed format, expected {_sampleRate}Hz {_channels}ch, received {audio.SampleRate}Hz {audio.Channels}ch.");

            var text = new StringBuilder();
            var samples = audio.Span;
            if (_buffer.Length == 0)
            {
                PushSamples(samples, text);
                return Append(text.ToString());
            }

            while (!samples.IsEmpty)
            {
                var count = Math.Min(samples.Length, _buffer.Length - _bufferCount);
                samples.Slice(0, count).CopyTo(_buffer.AsSpan(_bufferCount));
                samples = samples.Slice(count);
                _bufferCount += count;
                if (_bufferCount == _buffer.Length)
                {
                    PushSamples(_buffer, text);
                    _bufferCount = 0;
                }
            }
            return Append(text.ToString());
        }


        /// <summary>
        /// Pushes the buffered audio and finishes the stream.
        /// </summary>
        /// <returns>The text decoded since the last push, empty if none.</returns>
        public string Finish()
        {
            if (_isFinished)
                return string.Empty;

            var text = new StringBuilder();
            if (_bufferCount > 0)
            {
                PushSamples(_buffer.AsSpan(0, _bufferCount), text);
                _bufferCount = 0;
            }

            _isFinished = true;
            var result = nint.Zero;
            try
            {
                NativeApi.ThrowIfFailed(NativeApi.audiocpp_stream_finish(_session.GetSession(), out result), "stream finish");
                var pending = Append(text.ToString());
                var transcript = ReadText(result);
                var decoded = _decoded.ToString();
                if (transcript.Length > decoded.Length && transcript.StartsWith(decoded, StringComparison.Ordinal))
                    pending += Append(transcript.Substring(decoded.Length));

                return pending;
            }
            finally
            {
                NativeApi.audiocpp_result_free(result);
            }
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            if (_request == nint.Zero)
                return;

            if (!_session.IsClosed)
                NativeApi.audiocpp_stream_reset(_session.GetSession());

            NativeApi.audiocpp_request_free(_request);
            _request = nint.Zero;
        }


        /// <summary>
        /// Gets the chunk size the model prefers in frames, zero to push the audio as it arrives.
        /// </summary>
        private int GetChunkFrames()
        {
            var chunkFrames = _chunkSeconds > 0
                ? (int)Math.Round(_chunkSeconds * _sampleRate)
                : (int)Math.Max(0, _chunkSamples);
            if (_maxChunkSeconds <= 0)
                return chunkFrames;

            var maxChunkFrames = (int)Math.Round(_maxChunkSeconds * _sampleRate);
            return chunkFrames > 0 ? Math.Min(chunkFrames, maxChunkFrames) : maxChunkFrames;
        }


        /// <summary>
        /// Pushes the samples to the session and collects the text of the events it produced.
        /// </summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="text">The text.</param>
        private void PushSamples(ReadOnlySpan<float> samples, StringBuilder text)
        {
            var frames = samples.Length / _channels;
            if (frames == 0)
                return;

            fixed (float* samplesPtr = samples)
            {
                NativeApi.ThrowIfFailed(NativeApi.audiocpp_stream_push(_session.GetSession(), samplesPtr, (nuint)frames, _sampleRate, _channels, _position, out var streamEvent), "stream push");
                ReadEvent(streamEvent, text);
            }
            _position += frames;

            while (true)
            {
                NativeApi.ThrowIfFailed(NativeApi.audiocpp_stream_next_event(_session.GetSession(), out var streamEvent), "stream next event");
                if (streamEvent == nint.Zero)
                    break;

                ReadEvent(streamEvent, text);
            }
        }


        /// <summary>
        /// Appends the text to the transcript, windowed models return each window as a sentence without the space that separates it from the last.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The text as appended.</returns>
        private string Append(string text)
        {
            _decoded.Append(text);
            if (text.Length > 0 && _transcript.Length > 0 && IsSentenceEnd(_transcript[_transcript.Length - 1]) && char.IsLetterOrDigit(text[0]))
                text = " " + text;

            _transcript.Append(text);
            return text;
        }


        /// <summary>
        /// Determines whether the character ends a sentence or clause in a language that separates them with a space.
        /// </summary>
        /// <param name="value">The character.</param>
        private static bool IsSentenceEnd(char value)
        {
            return value == '.' || value == ',' || value == '!' || value == '?' || value == ';' || value == ':';
        }


        /// <summary>
        /// Reads the text of an event and frees it.
        /// </summary>
        /// <param name="streamEvent">The event.</param>
        /// <param name="text">The text.</param>
        private static void ReadEvent(nint streamEvent, StringBuilder text)
        {
            if (streamEvent == nint.Zero)
                return;

            try
            {
                text.Append(ReadText(NativeApi.audiocpp_event_as_result(streamEvent)));
            }
            finally
            {
                NativeApi.audiocpp_event_free(streamEvent);
            }
        }


        /// <summary>
        /// Reads the text of a result, empty if it has none.
        /// </summary>
        /// <param name="result">The result.</param>
        private static string ReadText(nint result)
        {
            if (result == nint.Zero)
                return string.Empty;

            if (NativeApi.audiocpp_result_text(result, out var textPtr, out _) != NativeApi.StatusType.Ok)
                return string.Empty;

            return NativeApi.PtrToString(textPtr);
        }
    }
}
