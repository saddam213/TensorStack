using System;
using System.Collections.Generic;
using System.Threading;
using TensorStack.AudioCpp.Common;

namespace TensorStack.AudioCpp.Native
{
    internal sealed class AudioCppContext : IDisposable
    {
        private const string ModeOffline = "offline";
        private const string ModeStreaming = "streaming";
        private const string PipelineVoxtralRealtime = "voxtral_realtime";
        private const double VoxtralRealtimeStepSeconds = 0.08;
        private const string TaskSpeech = "tts";
        private const string TaskClone = "clon";
        private readonly Action<LogLevelType, string> _logCallback;
        private readonly AudioCppModelSafeHandle _modelHandle;
        private readonly AudioCppOptions _options;
        private AudioCppSessionSafeHandle _sessionHandle;
        private Dictionary<string, string> _sessionOptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioCppContext"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="logCallback">The log callback.</param>
        public AudioCppContext(AudioCppOptions options, Action<LogLevelType, string> logCallback = null)
        {
            _options = options;
            _logCallback = logCallback;
            NativeApi.SetLogCallback(_logCallback);
            _modelHandle = new AudioCppModelSafeHandle(_options);
        }

        /// <summary>
        /// Gets the audio.cpp pipeline (model family) of the loaded model.
        /// </summary>
        public string Pipeline => _modelHandle.Pipeline;

        /// <summary>
        /// Gets the task of the current session, null if no request has run.
        /// </summary>
        public string Task => _sessionHandle?.Task;


        /// <summary>
        /// Determines whether the model supports the task.
        /// </summary>
        /// <param name="task">The task (gen, tts, clon, asr etc).</param>
        public bool IsTaskSupported(string task)
        {
            return _modelHandle.IsTaskSupported(task, ModeOffline);
        }


        /// <summary>
        /// Determines whether the model supports the task as a stream.
        /// </summary>
        /// <param name="task">The task (asr etc).</param>
        public bool IsStreamSupported(string task)
        {
            return _modelHandle.IsTaskSupported(task, ModeStreaming);
        }


        /// <summary>
        /// Generates audio (music, sound effects, speech).
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public AudioCppResult GenerateAudio(GenerateAudioOptions options, CancellationToken cancellationToken = default)
        {
            // Speech models take the input audio as the speaker reference and the task as the voice
            var isSpeech = IsTaskSupported(TaskSpeech) || IsTaskSupported(TaskClone);
            return Run(options.ToRequest(Pipeline, isSpeech), cancellationToken);
        }


        /// <summary>
        /// Generates text (speech recognition).
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public AudioCppResult GenerateText(GenerateTextOptions options, CancellationToken cancellationToken = default)
        {
            return Run(options.ToRequest(), cancellationToken);
        }


        /// <summary>
        /// Starts a text stream (live speech recognition), the stream uses the context session so only one can run at a time.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="sampleRate">The sample rate of the audio that will be streamed.</param>
        /// <param name="channels">The channels of the audio that will be streamed.</param>
        public AudioCppStream CreateTextStream(GenerateTextOptions options, int sampleRate, int channels)
        {
            var request = options.ToRequest(sampleRate, channels);
            var session = GetSession(GetSupportedTask(request.Tasks, ModeStreaming), ModeStreaming, request.SessionOptions);
            var requestOptions = FilterOptions(request.Options, _modelHandle.RequestOptions, "request");
            return new AudioCppStream(session, request.ToUnmanaged(requestOptions), sampleRate, channels, GetMaxStreamChunkSeconds());
        }


        /// <summary>
        /// Gets the longest chunk to push to a stream, zero to use the chunk size the model prefers.
        /// Voxtral Realtime decodes one step per 80ms but prefers 105ms chunks, and a push that spans two steps only returns the text of one.
        /// </summary>
        private double GetMaxStreamChunkSeconds()
        {
            return Pipeline == PipelineVoxtralRealtime ? VoxtralRealtimeStepSeconds : 0;
        }


        /// <summary>
        /// Runs the request.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private AudioCppResult Run(AudioCppRequest request, CancellationToken cancellationToken = default)
        {
            // Session
            var session = GetSession(GetSupportedTask(request.Tasks, ModeOffline), ModeOffline, request.SessionOptions);

            // Request
            var referenceFile = default(string);
            var nativeRequest = nint.Zero;
            var nativeResult = nint.Zero;
            try
            {
                referenceFile = WaveFile.WriteTempFile(request.ReferenceAudio);
                var requestOptions = FilterOptions(GetRequestOptions(request, referenceFile), _modelHandle.RequestOptions, "request");
                nativeRequest = request.ToUnmanaged(requestOptions);
                cancellationToken.ThrowIfCancellationRequested();

                // Run, the C ABI has no cancellation so this blocks until the task completes
                NativeApi.ThrowIfFailed(NativeApi.audiocpp_session_run(session.GetSession(), nativeRequest, out nativeResult), $"'{session.Task}' run");
                cancellationToken.ThrowIfCancellationRequested();

                // Result
                return NativeApiExtensions.ToManaged(nativeResult);
            }
            finally
            {
                NativeApi.audiocpp_result_free(nativeResult);
                NativeApi.audiocpp_request_free(nativeRequest);
                WaveFile.DeleteTempFile(referenceFile);
            }
        }


        /// <summary>
        /// Gets the request options, with the reference_audio option set to the WAV file of the reference audio.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="referenceFile">The WAV file of the reference audio, null if the request has none.</param>
        private static Dictionary<string, string> GetRequestOptions(AudioCppRequest request, string referenceFile)
        {
            if (string.IsNullOrEmpty(referenceFile))
                return request.Options;

            return new Dictionary<string, string>(request.Options ?? [])
            {
                ["reference_audio"] = referenceFile
            };
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _sessionHandle?.Dispose();
            _modelHandle?.Dispose();
            NativeApi.SetLogCallback(null);
        }


        /// <summary>
        /// Gets the first task the loaded model supports.
        /// </summary>
        /// <param name="tasks">The candidate tasks.</param>
        /// <param name="mode">The mode (offline, streaming).</param>
        private string GetSupportedTask(string[] tasks, string mode)
        {
            foreach (var task in tasks)
            {
                if (_modelHandle.IsTaskSupported(task, mode))
                    return task;
            }
            throw new NotSupportedException($"audio.cpp pipeline '{Pipeline}' does not support {mode} task '{string.Join("' or '", tasks)}'.");
        }


        /// <summary>
        /// Gets the session for the task, a session is bound to a single task and mode and loads its weights with the session options (e.g. lora, lora_scale),
        /// so it is recreated when the task, the mode or the session options change.
        /// </summary>
        /// <param name="task">The task.</param>
        /// <param name="mode">The mode (offline, streaming).</param>
        /// <param name="requestOptions">The request session options.</param>
        private AudioCppSessionSafeHandle GetSession(string task, string mode, Dictionary<string, string> requestOptions)
        {
            var sessionOptions = FilterOptions(_options.ToSessionOptions(requestOptions), _modelHandle.SessionOptions, "session");
            if (_sessionHandle != null && _sessionHandle.Task == task && _sessionHandle.Mode == mode && IsEqual(_sessionOptions, sessionOptions))
                return _sessionHandle;

            if (_sessionHandle != null)
                _logCallback?.Invoke(LogLevelType.Info, $"Recreating '{task}' session, task, mode or session options changed.");

            _sessionHandle?.Dispose();
            _sessionHandle = null;
            _sessionOptions = null;

            _sessionHandle = new AudioCppSessionSafeHandle(_modelHandle, task, mode, _options, sessionOptions);
            _sessionOptions = sessionOptions;
            return _sessionHandle;
        }


        /// <summary>
        /// Determines whether the option sets are equal.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="other">The other options.</param>
        private static bool IsEqual(Dictionary<string, string> options, Dictionary<string, string> other)
        {
            if (options == null || other == null)
                return options == other;

            if (options.Count != other.Count)
                return false;

            foreach (var option in options)
            {
                if (!other.TryGetValue(option.Key, out var value) || !string.Equals(option.Value, value, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }


        /// <summary>
        /// Filters the options to those the model declares, pipelines validate their options strictly.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="declared">The declared option names.</param>
        /// <param name="scope">The scope name.</param>
        private Dictionary<string, string> FilterOptions(Dictionary<string, string> options, IReadOnlySet<string> declared, string scope)
        {
            var result = new Dictionary<string, string>();
            if (options == null)
                return result;

            foreach (var option in options)
            {
                if (option.Value == null)
                    continue;

                // Options may be declared with or without the pipeline prefix
                var prefixedKey = $"{Pipeline}.{option.Key}";
                if (declared.Count == 0 || declared.Contains(option.Key))
                    result[option.Key] = option.Value;
                else if (declared.Contains(prefixedKey))
                    result[prefixedKey] = option.Value;
                else
                    _logCallback?.Invoke(LogLevelType.Debug, $"Skipped {scope} option '{option.Key}', not declared by pipeline '{Pipeline}'.");
            }
            return result;
        }
    }
}
