using System;
using System.Text;
using System.Threading;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// A speech recognition model loaded on the NPU through the StrixFlow library.
    /// </summary>
    internal sealed unsafe class FastFlowLMTranscriber : IDisposable
    {
        private const int ContextSize = 2048;
        private const int TextBufferSize = 256 * 1024;
        private readonly FastFlowLMModelSafeHandle _modelHandle;
        private readonly FastFlowLMWhisperSafeHandle _whisperHandle;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMTranscriber"/> class.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="modelInfo">The entry of the model in the FastFlowLM model list, as JSON.</param>
        /// <param name="isWhisper">Whether the model is a Whisper model.</param>
        public FastFlowLMTranscriber(string modelDirectory, string modelInfo, bool isWhisper)
        {
            if (isWhisper)
            {
                NativeApi.ThrowOnError(NativeApi.sf_whisper_load(modelDirectory, modelInfo, out var whisper), "load the model");
                _whisperHandle = new FastFlowLMWhisperSafeHandle(whisper);
                return;
            }

            NativeApi.ThrowOnError(NativeApi.sf_model_load(modelDirectory, modelInfo, ContextSize, out var model), "load the model");
            _modelHandle = new FastFlowLMModelSafeHandle(model);
            if (NativeApi.sf_transcribe_supported(model) != 1)
            {
                _modelHandle.Dispose();
                throw new Exception("The model is not a speech recognition model.");
            }
        }


        /// <summary>
        /// Transcribes audio, the samples are handed to the library as they are.
        /// </summary>
        /// <param name="samples">The samples, interleaved.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="language">The language as a name or ISO 639-1 code, null to detect it.</param>
        /// <param name="chunkMilliseconds">The audio per step for a model that reports text in pieces, 0 to transcribe the clip in one go. Whisper reports its text at the end.</param>
        /// <param name="textCallback">The callback that receives each piece of text once it is final.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public string Transcribe(ReadOnlyMemory<float> samples, int channels, int sampleRate, string language, int chunkMilliseconds, Action<string> textCallback, CancellationToken cancellationToken)
        {
            var buffer = new byte[TextBufferSize];
            var count = buffer.Length;
            using (var media = new MediaBuffers())
            {
                media.AddAudio(samples, channels, sampleRate);
                var audio = media.ToArray()[0];
                fixed (byte* bufferPtr = buffer)
                {
                    if (_whisperHandle != null)
                    {
                        var whisperResult = NativeApi.sf_whisper_transcribe(_whisperHandle.DangerousGetHandle(), &audio, language, null, 0, bufferPtr, ref count);
                        cancellationToken.ThrowIfCancellationRequested();
                        NativeApi.ThrowOnError(whisperResult, "transcribe the audio");
                        var transcript = Encoding.UTF8.GetString(buffer, 0, count).Trim();
                        textCallback?.Invoke(transcript);
                        return transcript;
                    }

                    using (var callback = new NativeCallback(cancellationToken, textCallback))
                    {
                        var result = NativeApi.sf_transcribe(_modelHandle.DangerousGetHandle(), &audio, language, null, chunkMilliseconds, NativeCallback.Text, NativeCallback.IsCancelled, callback.User, bufferPtr, ref count);
                        cancellationToken.ThrowIfCancellationRequested();
                        NativeApi.ThrowOnError(result, "transcribe the audio");
                        return Encoding.UTF8.GetString(buffer, 0, count).Trim();
                    }
                }
            }
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _modelHandle?.Dispose();
            _whisperHandle?.Dispose();
        }
    }
}
