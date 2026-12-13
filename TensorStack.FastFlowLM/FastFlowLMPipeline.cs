using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Audio;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.FastFlowLM.Common;
using TensorStack.FastFlowLM.Native;
using TensorStack.LLM;
using TensorStack.LLM.Common;
using TensorStack.LLM.Tools;

namespace TensorStack.FastFlowLM
{
    /// <summary>
    /// Runs a language or speech recognition model on the NPU with FastFlowLM.
    /// </summary>
    public sealed class FastFlowLMPipeline : IDisposable
    {
        private const string ModelListFile = "model_list.json";
        private readonly ILogger _logger;
        private readonly string _directory;
        private readonly IProgress<PipelineProgress> _progressCallback;
        private FastFlowLMContext _context;
        private FastFlowLMTranscriber _transcriber;
        private FastFlowLMModel _model;
        private int _contextSize;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMPipeline"/> class.
        /// </summary>
        /// <param name="backendPath">The folder the FastFlowLM runtime is installed in.</param>
        /// <param name="progressCallback">The progress callback, receives the generated text.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMPipeline(string backendPath, IProgress<PipelineProgress> progressCallback = null, ILogger logger = null)
        {
            _logger = logger;
            _directory = backendPath;
            _progressCallback = progressCallback;
            if (!File.Exists(Path.Combine(backendPath, NativeApi.Library)))
                throw new Exception($"Failed to find the FastFlowLM runtime: {backendPath}");
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMPipeline"/> class.
        /// </summary>
        /// <param name="backend">The backend environment.</param>
        /// <param name="progressCallback">The progress callback, receives the generated text.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMPipeline(FastFlowLMBackend backend, IProgress<PipelineProgress> progressCallback = null, ILogger logger = null)
            : this(backend.GetDirectory(), progressCallback, logger) { }

        public bool IsLoaded => _context is not null || _transcriber is not null;
        public string Description => _model?.Tag;
        public int ContextSize => _context?.MaxContextSize ?? _contextSize;
        public bool IsVisionSupported => _context is not null && _model.IsVisionSupported;
        public bool IsAudioSupported => _context is not null && _model.IsAudioSupported;
        public bool IsTranscriptionModel => _model?.IsTranscription ?? false;
        public bool IsToolCallsSupported => _model?.IsToolCallsSupported ?? false;


        /// <summary>
        /// Loads the model on the NPU.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task LoadAsync(FastFlowLMOptions options, CancellationToken cancellationToken = default)
        {
            Unload();

            var timestamp = Stopwatch.GetTimestamp();
            var modelDirectory = Directory.Exists(options.ModelPath) ? Path.GetFullPath(options.ModelPath) : Path.GetDirectoryName(Path.GetFullPath(options.ModelPath));
            _model = FindModel(Path.GetFileName(modelDirectory.TrimEnd(Path.DirectorySeparatorChar)));
            _contextSize = options.ContextSize > 0 ? options.ContextSize : _model.ContextSize;
            await Task.Run(() =>
            {
                var version = NativeApi.LoadNativeLibrary(_directory);
                if (_model.IsTranscription)
                {
                    _transcriber = new FastFlowLMTranscriber(modelDirectory, _model.Json, _model.IsWhisper);
                    _logger?.LogInformation("[FastFlowLM] Model loaded, Model: {Tag}, Library: {Version}, Elapsed: {Elapsed:c}", _model.Tag, version, Stopwatch.GetElapsedTime(timestamp));
                    return;
                }

                _context = new FastFlowLMContext(options, modelDirectory, _model.Json, _model.ContextSize, _model.IsVisionSupported, _model.IsAudioSupported, OnNativeLogCallback);
                _logger?.LogInformation("[FastFlowLM] Model loaded, Model: {Tag}, Library: {Version}, Context: {ContextSize} of {MaxContextSize}, Resize: {Resize}, Elapsed: {Elapsed:c}", _model.Tag, version, _context.ContextSize, _context.MaxContextSize, _context.IsResizeSupported ? "In place" : "Move", Stopwatch.GetElapsedTime(timestamp));
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }


        /// <summary>
        /// Generates text
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public TextInput GenerateText(GenerateTextOptions options, CancellationToken cancellationToken = default)
        {
            if (_context == null)
                throw new InvalidOperationException("FastFlowLM language model is not loaded.");

            var timestamp = Stopwatch.GetTimestamp();
            var result = _context.GenerateText(options, ReportText, cancellationToken);
            _logger?.LogInformation("[FastFlowLM] Generate text complete, Tokens: {TokenCount}, Context: {ContextSize} of {MaxContextSize}, Elapsed: {Elapsed:c}", result.TokenCount, _context.ContextSize, _context.MaxContextSize, Stopwatch.GetElapsedTime(timestamp));
            return result;
        }


        /// <summary>
        /// Generates text
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task<TextInput> GenerateTextAsync(GenerateTextOptions options, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => GenerateText(options, cancellationToken), cancellationToken);
        }


        /// <summary>
        /// Generates text with tools: runs the tools the model calls and generates again until it answers.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="tools">The tools the model can call.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task<TextInput> GenerateTextAsync(GenerateTextOptions options, IEnumerable<ToolBase> tools, CancellationToken cancellationToken = default)
        {
            var toolPipeline = new ToolPipeline(tools, _logger) { ContextSize = ContextSize };
            options.Conversation ??= [new ConversationMessage(ConversationRole.User, options.Prompt)];
            return toolPipeline.RunAsync((request, token) =>
            {
                options.Conversation.AddRange(request.Messages);
                options.Tools = request.Tools;
                return GenerateTextAsync(options, token);
            }, cancellationToken);
        }


        /// <summary>
        /// Transcribes audio to text with a speech recognition model.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task<TextInput> TranscribeAsync(TranscribeOptions options, CancellationToken cancellationToken = default)
        {
            if (_transcriber == null)
                throw new InvalidOperationException(_model is null ? "FastFlowLM model is not loaded." : $"FastFlowLM model '{_model.Tag}' is not a speech recognition model.");
            if (options.InputAudio is null)
                throw new ArgumentException("Input audio is required.", nameof(options));

            return Task.Run(() =>
            {
                var timestamp = Stopwatch.GetTimestamp();
                var pieceTimestamp = timestamp;
                var text = _transcriber.Transcribe(WaveEncoder.Encode(options.InputAudio), string.IsNullOrEmpty(options.Language) ? null : options.Language, options.ChunkDuration, piece =>
                {
                    ReportText(piece, 0, (float)Stopwatch.GetElapsedTime(pieceTimestamp).TotalMilliseconds);
                    pieceTimestamp = Stopwatch.GetTimestamp();
                }, cancellationToken);

                var seconds = (double)options.InputAudio.Samples / options.InputAudio.SampleRate;
                _logger?.LogInformation("[FastFlowLM] Transcribe complete, Audio: {Seconds:F1}s, Characters: {Length}, Elapsed: {Elapsed:c}", seconds, text.Length, Stopwatch.GetElapsedTime(timestamp));
                return new TextInput(text);
            }, cancellationToken);
        }


        /// <summary>
        /// Transcribes audio that is still arriving, for example from a microphone, with a speech recognition model.
        /// </summary>
        /// <param name="options">The options, the input audio is ignored.</param>
        /// <param name="inputAudio">The audio chunks, every chunk must have the same sample rate.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The text recognised since the last result, the results concatenate into the transcript.</returns>
        public async IAsyncEnumerable<string> GenerateTextStreamAsync(TranscribeOptions options, IAsyncEnumerable<AudioTensor> inputAudio, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (_transcriber == null)
                throw new InvalidOperationException(_model is null ? "FastFlowLM model is not loaded." : $"FastFlowLM model '{_model.Tag}' is not a speech recognition model.");

            // The audio is read as it arrives, however long a transcription takes
            var timestamp = Stopwatch.GetTimestamp();
            var transcriber = _transcriber;
            var language = string.IsNullOrEmpty(options.Language) ? null : options.Language;
            var chunks = Channel.CreateUnbounded<AudioTensor>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            var reader = Task.Run(async () =>
            {
                try
                {
                    await foreach (var audio in inputAudio.WithCancellation(cancellationToken))
                    {
                        chunks.Writer.TryWrite(audio);
                    }
                    chunks.Writer.TryComplete();
                }
                catch (Exception ex)
                {
                    chunks.Writer.TryComplete(ex);
                }
            }, CancellationToken.None);

            // Transcribe
            var transcript = default(LiveTranscript);
            string Transcribe(float[] samples) => transcriber.Transcribe(WaveEncoder.Encode(samples, transcript.SampleRate, 1), language, 0, null, cancellationToken);
            while (await chunks.Reader.WaitToReadAsync(cancellationToken))
            {
                while (chunks.Reader.TryRead(out var audio))
                {
                    transcript ??= new LiveTranscript(audio.SampleRate);
                    transcript.Add(audio.Channels == 1 ? audio.Memory.Span : audio.ToMono().Memory.Span);
                }

                if (!transcript.IsUpdateDue)
                    continue;

                var text = await Task.Run(() => transcript.Update(Transcribe, false), CancellationToken.None);
                if (text.Length > 0)
                    yield return text;
            }

            // The audio has ended, the rest of the text is complete
            await reader;
            cancellationToken.ThrowIfCancellationRequested();
            if (transcript != null)
            {
                var remaining = await Task.Run(() => transcript.Update(Transcribe, true), CancellationToken.None);
                if (remaining.Length > 0)
                    yield return remaining;
            }
            _logger?.LogInformation("[FastFlowLM] Generate text stream complete, Elapsed: {Elapsed:c}", Stopwatch.GetElapsedTime(timestamp));
        }


        /// <summary>
        /// Unloads the model.
        /// </summary>
        public void Unload()
        {
            _context?.Dispose();
            _context = null;
            _transcriber?.Dispose();
            _transcriber = null;
        }


        /// <summary>
        /// Unloads the model.
        /// </summary>
        public void Dispose()
        {
            Unload();
        }


        /// <summary>
        /// Called when the language model context logs a message.
        /// </summary>
        /// <param name="level">The level.</param>
        /// <param name="message">The message.</param>
        private void OnNativeLogCallback(LogLevelType level, string message)
        {
            var logLevel = level switch
            {
                LogLevelType.Info => LogLevel.Information,
                LogLevelType.Debug => LogLevel.Debug,
                LogLevelType.Warn => LogLevel.Warning,
                LogLevelType.Error => LogLevel.Error,
                _ => LogLevel.Trace
            };
            _logger?.Log(logLevel, "[FastFlowLM] {message}", message);
        }


        /// <summary>
        /// Reports generated or transcribed text and the context size as progress.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="tokenCount">The total token count.</param>
        /// <param name="elapsed">The elapsed milliseconds per token, or of a piece of transcribed text.</param>
        private void ReportText(string text, int tokenCount, float elapsed)
        {
            _progressCallback?.Report(new PipelineProgress
            {
                Key = "Generate",
                Subkey = "Token",
                ElapsedKey = "Token",
                Message = text,
                Value = tokenCount,
                Maximum = _context?.ContextSize ?? _contextSize,
                BatchMaximum = _context?.MaxContextSize ?? _contextSize,
                Elapsed = elapsed,
                Timestamp = DateTime.UtcNow
            });
        }


        /// <summary>
        /// Finds the model in the FastFlowLM catalogue by the name of its folder.
        /// </summary>
        /// <param name="name">The folder name, e.g. Qwen3.5-4B-NPU2.</param>
        private FastFlowLMModel FindModel(string name)
        {
            var modelList = JsonNode.Parse(File.ReadAllText(Path.Combine(_directory, ModelListFile)));
            foreach (var family in modelList["models"].AsObject())
            {
                if (family.Value is not JsonObject sizes)
                    continue;

                foreach (var size in sizes)
                {
                    if (size.Value is not JsonObject model || !string.Equals(model["name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var modelFamily = model["details"]?["family"]?.GetValue<string>() ?? string.Empty;
                    return new FastFlowLMModel(
                        $"{family.Key}:{size.Key}",
                        model["default_context_length"]?.GetValue<int>() ?? 0,
                        model["vlm"]?.GetValue<bool>() ?? false,
                        model["asr"]?.GetValue<bool>() ?? false,
                        model["tools"]?.GetValue<bool>() ?? false,
                        IsTranscription(model),
                        modelFamily.StartsWith("whisper", StringComparison.OrdinalIgnoreCase),
                        model.ToJsonString());
                }
            }

            throw new Exception($"Model '{name}' is not in the FastFlowLM model list, the model folder must be named as FastFlowLM names the model.");
        }


        /// <summary>
        /// Determines whether a catalogue model only transcribes speech.
        /// </summary>
        /// <param name="model">The catalogue model.</param>
        private static bool IsTranscription(JsonObject model)
        {
            var labels = (model["label"] as JsonArray ?? []).Select(x => x?.GetValue<string>()).ToArray();
            return labels.Contains("transcription") && !labels.Contains("chat-transcription");
        }


        /// <summary>
        /// A model of the FastFlowLM catalogue.
        /// </summary>
        /// <param name="Tag">The tag FastFlowLM names the model by, e.g. qwen3.5:4b.</param>
        /// <param name="ContextSize">The default context size in tokens.</param>
        /// <param name="IsVisionSupported">Whether the model accepts image input.</param>
        /// <param name="IsAudioSupported">Whether the model accepts audio input.</param>
        /// <param name="IsToolCallsSupported">Whether the model can call tools.</param>
        /// <param name="IsTranscription">Whether the model only transcribes speech.</param>
        /// <param name="IsWhisper">Whether the model is a Whisper model.</param>
        /// <param name="Json">The entry of the model in the model list.</param>
        private sealed record FastFlowLMModel(string Tag, int ContextSize, bool IsVisionSupported, bool IsAudioSupported, bool IsToolCallsSupported, bool IsTranscription, bool IsWhisper, string Json);
    }
}
