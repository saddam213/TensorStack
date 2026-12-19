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
    /// Runs a language, speech recognition, image, audio or video model on the NPU through StrixFlow.
    /// </summary>
    public sealed class FastFlowLMPipeline : IDisposable
    {
        private const string ModelListFile = "model_list.json";
        private readonly ILogger _logger;
        private readonly string _directory;
        private readonly IProgress<PipelineProgress> _progressCallback;
        private FastFlowLMContext _context;
        private FastFlowLMTranscriber _transcriber;
        private FastFlowLMImageContext _imageContext;
        private FastFlowLMAudioContext _audioContext;
        private FastFlowLMVideoContext _videoContext;
        private FastFlowLMModel _model;
        private string _diffusionModelName;
        private int _maxContextSize;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMPipeline"/> class.
        /// </summary>
        /// <param name="backendPath">The folder the FastFlowLM runtime is installed in.</param>
        /// <param name="progressCallback">The progress callback: the generated text, or the stages and steps of an image, song or video.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMPipeline(string backendPath, IProgress<PipelineProgress> progressCallback = null, ILogger logger = null)
        {
            _logger = logger;
            _directory = backendPath;
            _progressCallback = progressCallback;
            if (!File.Exists(Path.Combine(backendPath, NativeApi.LibraryFile)))
                throw new Exception($"Failed to find the FastFlowLM runtime: {backendPath}");
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMPipeline"/> class.
        /// </summary>
        /// <param name="backend">The backend environment.</param>
        /// <param name="progressCallback">The progress callback: the generated text, or the stages and steps of an image, song or video.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMPipeline(FastFlowLMBackend backend, IProgress<PipelineProgress> progressCallback = null, ILogger logger = null)
            : this(backend.GetDirectory(), progressCallback, logger) { }

        public bool IsLoaded => _context is not null || _transcriber is not null || _imageContext is not null || _audioContext is not null || _videoContext is not null;
        public string Description => _model?.Tag ?? _diffusionModelName;
        public int ContextSize => _context?.MaxContextSize ?? _maxContextSize;
        public bool IsVisionSupported => _context is not null && _model.IsVisionSupported;
        public bool IsAudioSupported => _context is not null && _model.IsAudioSupported;
        public bool IsTranscriptionModel => _model?.IsTranscription ?? false;
        public bool IsToolCallsSupported => _model?.IsToolCallsSupported ?? false;
        public bool IsImageModel => _imageContext is not null;
        public IReadOnlyList<int> ImageSizes => _imageContext?.Sizes ?? [];
        public IReadOnlyList<int> ImageEditSizes => _imageContext?.EditSizes ?? [];
        public int ImageSteps => _imageContext?.DefaultSteps ?? 0;
        public int ImageMaxSteps => _imageContext?.MaxSteps ?? 0;
        public int ImageSizeStep => _imageContext?.SizeStep ?? _videoContext?.SizeStep ?? 0;
        public int ImageMinSize => _imageContext?.MinSize ?? _videoContext?.MinSize ?? 0;
        public int ImageMaxPixels => _imageContext?.MaxPixels ?? 0;
        public bool IsAudioModel => _audioContext is not null;
        public int AudioSampleRate => _audioContext?.SampleRate ?? 0;
        public float AudioMaxSeconds => _audioContext?.MaxSeconds ?? 0;
        public bool IsVideoModel => _videoContext is not null;
        public int VideoFirstFrames => _videoContext?.FirstFrames ?? 0;
        public int VideoFrameStep => _videoContext?.FrameStep ?? 0;
        public float VideoFrameRate => _videoContext?.FrameRate ?? 0;
        public int VideoMaxTokens => _videoContext?.MaxTokens ?? 0;
        public float DiffusionGuidance => DiffusionContext?.DefaultGuidance ?? 0;
        public SamplingSupport DiffusionSamplingSupport => DiffusionContext?.SamplingSupport ?? SamplingSupport.None;
        private FastFlowLMDiffusionContext DiffusionContext => (FastFlowLMDiffusionContext)_imageContext ?? (FastFlowLMDiffusionContext)_audioContext ?? _videoContext;


        /// <summary>
        /// Loads the model on the NPU.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task LoadAsync(FastFlowLMOptions options, CancellationToken cancellationToken = default)
        {
            Unload();

            // Model folder: the path itself, or the folder of a file in it (a model.config, which may not be there yet)
            var timestamp = Stopwatch.GetTimestamp();
            var modelPath = Path.GetFullPath(options.ModelPath);
            var modelDirectory = Directory.Exists(modelPath) ? modelPath : Path.GetDirectoryName(modelPath);
            if (!Directory.Exists(modelDirectory))
                throw new DirectoryNotFoundException($"Model folder not found: {options.ModelPath}");

            var modelName = Path.GetFileName(modelDirectory.TrimEnd(Path.DirectorySeparatorChar));
            try
            {
                await Task.Run(() =>
                {
                    var version = NativeApi.LoadNativeLibrary(_directory);

                    // Image, audio and video models are not in the FastFlowLM catalogue, the model folder describes itself (its model.config or bundle.json)
                    var diffusionKind = NativeApi.ThrowOnError(NativeApi.sf_model_kind(modelDirectory), "read the model kind");
                    if (diffusionKind != NativeApi.ModelNone)
                    {
                        LoadDiffusionModel(options, modelDirectory, modelName, diffusionKind, version, timestamp);
                        return;
                    }

                    _model = FindModel(modelName);
                    _maxContextSize = options.ContextSize > 0 ? options.ContextSize : _model.ContextSize;

                    if (_model.IsTranscription)
                    {
                        _transcriber = new FastFlowLMTranscriber(modelDirectory, _model.Json, _model.IsWhisper);
                        _logger?.LogInformation("[FastFlowLM] Model loaded, Model: {Tag}, FastFlowLM: {Version}, Elapsed: {Elapsed:c}", _model.Tag, version, Stopwatch.GetElapsedTime(timestamp));
                        return;
                    }

                    _context = new FastFlowLMContext(options, modelDirectory, _model.Json, _model.ContextSize, _model.IsVisionSupported, _model.IsAudioSupported, OnNativeLogCallback);
                    _logger?.LogInformation("[FastFlowLM] Model loaded, Model: {Tag}, FastFlowLM: {Version}, Context: {ContextSize} of {MaxContextSize}, Resize: {Resize}, Elapsed: {Elapsed:c}", _model.Tag, version, _context.ContextSize, _context.MaxContextSize, _context.IsResizeSupported ? "In place" : "Move", Stopwatch.GetElapsedTime(timestamp));
                }, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch
            {
                // A load that failed part way leaves nothing behind (the model name, the context size of the last one)
                Unload();
                throw;
            }
        }


        /// <summary>
        /// Loads an image, audio or video model; the native library must be loaded first.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="modelName">The model name, the name of its folder.</param>
        /// <param name="kind">The kind of the model, sf_model_kind's: image, audio or video.</param>
        /// <param name="version">The FastFlowLM version the library was built from.</param>
        /// <param name="timestamp">The timestamp the load started at.</param>
        private void LoadDiffusionModel(FastFlowLMOptions options, string modelDirectory, string modelName, int kind, string version, long timestamp)
        {
            _diffusionModelName = modelName;
            if (kind == NativeApi.ModelAudio)
            {
                _audioContext = new FastFlowLMAudioContext(modelDirectory, options.KernelsPath, options.ComponentPaths, options.IsLowMemory, _logger);
                _logger?.LogInformation("[FastFlowLM] Audio model loaded, Model: {Model}, FastFlowLM: {Version}, SampleRate: {SampleRate}, MaxSeconds: {MaxSeconds}, Steps: {Steps}, Guidance: {Guidance}, Sampling: {Sampling}, Elapsed: {Elapsed:c}", modelName, version, _audioContext.SampleRate, _audioContext.MaxSeconds, _audioContext.DefaultSteps, _audioContext.DefaultGuidance, _audioContext.SamplingSupport, Stopwatch.GetElapsedTime(timestamp));
                return;
            }

            if (kind == NativeApi.ModelVideo)
            {
                _videoContext = new FastFlowLMVideoContext(modelDirectory, options.KernelsPath, options.ComponentPaths, options.IsLowMemory, _logger);
                _logger?.LogInformation("[FastFlowLM] Video model loaded, Model: {Model}, FastFlowLM: {Version}, FrameStep: {FrameStep}, FrameRate: {FrameRate}, MaxTokens: {MaxTokens}, Steps: {Steps}, Guidance: {Guidance}, Sampling: {Sampling}, Elapsed: {Elapsed:c}", modelName, version, _videoContext.FrameStep, _videoContext.FrameRate, _videoContext.MaxTokens, _videoContext.DefaultSteps, _videoContext.DefaultGuidance, _videoContext.SamplingSupport, Stopwatch.GetElapsedTime(timestamp));
                return;
            }

            _imageContext = new FastFlowLMImageContext(modelDirectory, options.KernelsPath, options.ComponentPaths, options.IsLowMemory, _logger);
            _logger?.LogInformation("[FastFlowLM] Image model loaded, Model: {Model}, FastFlowLM: {Version}, Sizes: {Sizes}, EditSizes: {EditSizes}, Steps: {Steps}, Guidance: {Guidance}, Sampling: {Sampling}, Elapsed: {Elapsed:c}", modelName, version, string.Join(", ", _imageContext.Sizes), string.Join(", ", _imageContext.EditSizes), _imageContext.DefaultSteps, _imageContext.DefaultGuidance, _imageContext.SamplingSupport, Stopwatch.GetElapsedTime(timestamp));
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
                var audio = options.InputAudio;
                var text = _transcriber.Transcribe(audio.Memory, audio.Channels, audio.SampleRate, string.IsNullOrEmpty(options.Language) ? null : options.Language, options.ChunkDuration, piece =>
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
            string Transcribe(float[] samples) => transcriber.Transcribe(samples, 1, transcript.SampleRate, language, 0, null, cancellationToken);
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
        /// Generates an image with an image model: the denoising steps run on the NPU, the text encoder and VAE on the NPU or the
        /// CPU depending on the model. With input images the image is edited: every input is centre cropped and resized to the output size.
        /// </summary>
        /// <param name="options">The options, the width and height are multiples of <see cref="ImageSizeStep"/>.</param>
        /// <param name="cancellationToken">The cancellation token, an image stops between its stages.</param>
        public ImageTensor GenerateImage(GenerateImageOptions options, CancellationToken cancellationToken = default)
        {
            if (_imageContext == null)
                throw new InvalidOperationException(_model is null ? "FastFlowLM image model is not loaded." : $"FastFlowLM model '{_model.Tag}' is not an image model.");

            // Generate
            var timestamp = Stopwatch.GetTimestamp();
            var stepCount = _imageContext.GetStepCount(options.Steps);
            var progress = new StageProgress(_progressCallback, stepCount, _imageContext.GetPreview);
            var result = _imageContext.Generate(options, progress.OnStage, cancellationToken);
            _logger?.LogInformation("[FastFlowLM] Generate image complete, Size: {Width} x {Height}, Steps: {Steps}, References: {References}, Strength: {Strength}, Guidance: {Guidance}, Sampler: {Sampler}, Scheduler: {Scheduler}, Elapsed: {Elapsed:c}", options.Width, options.Height, stepCount, options.InputImages?.Count ?? 0, options.StartImage is null ? 0 : options.Strength, options.GuidanceScale, options.Sampler, options.Scheduler, Stopwatch.GetElapsedTime(timestamp));
            return result;
        }


        /// <summary>
        /// Generates an image with an image model: the denoising steps run on the NPU, the text encoder and VAE on the NPU or the
        /// CPU depending on the model.
        /// </summary>
        /// <param name="options">The options, the width and height are multiples of <see cref="ImageSizeStep"/>.</param>
        /// <param name="cancellationToken">The cancellation token, an image stops between its stages.</param>
        public Task<ImageTensor> GenerateImageAsync(GenerateImageOptions options, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => GenerateImage(options, cancellationToken), cancellationToken);
        }


        /// <summary>
        /// Generates a song with an audio model: the caption and lyrics are read on the CPU, the denoising steps run on the NPU
        /// and the latents are decoded on the CPU.
        /// </summary>
        /// <param name="options">The options, the duration in seconds up to <see cref="AudioMaxSeconds"/> (0: a minute, or the longest song if shorter).</param>
        /// <param name="cancellationToken">The cancellation token, a song stops between its stages.</param>
        public AudioTensor GenerateAudio(GenerateAudioOptions options, CancellationToken cancellationToken = default)
        {
            if (_audioContext == null)
                throw new InvalidOperationException("FastFlowLM audio model is not loaded.");

            // Generate
            var timestamp = Stopwatch.GetTimestamp();
            var duration = _audioContext.GetDuration(options.Duration);
            var stepCount = _audioContext.GetStepCount(options.Steps);
            var progress = new StageProgress(_progressCallback, stepCount);
            var result = _audioContext.Generate(options, progress.OnStage, cancellationToken);
            _logger?.LogInformation("[FastFlowLM] Generate audio complete, Duration: {Duration}, Steps: {Steps}, Elapsed: {Elapsed:c}", duration, stepCount, Stopwatch.GetElapsedTime(timestamp));
            return result;
        }


        /// <summary>
        /// Generates a song with an audio model.
        /// </summary>
        /// <param name="options">The options, the duration in seconds up to <see cref="AudioMaxSeconds"/>.</param>
        /// <param name="cancellationToken">The cancellation token, a song stops between its stages.</param>
        public Task<AudioTensor> GenerateAudioAsync(GenerateAudioOptions options, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => GenerateAudio(options, cancellationToken), cancellationToken);
        }


        /// <summary>
        /// Generates a video with a video model: the prompt is read on the CPU, the denoising steps run on the NPU and the
        /// latents are decoded to frames (on the CPU; MiniMax-H3-Video runs its decoder blocks on the NPU).
        /// </summary>
        /// <param name="options">The options: width and height multiples of <see cref="ImageSizeStep"/>, the frame count <see cref="VideoFirstFrames"/>
        /// plus a multiple of <see cref="VideoFrameStep"/> (0: about five seconds), the frame rate 0 for the model's.</param>
        /// <param name="cancellationToken">The cancellation token, a video stops between its stages.</param>
        public VideoSequence GenerateVideo(GenerateVideoOptions options, CancellationToken cancellationToken = default)
        {
            if (_videoContext == null)
                throw new InvalidOperationException("FastFlowLM video model is not loaded.");

            // Generate
            var timestamp = Stopwatch.GetTimestamp();
            var frames = _videoContext.GetFrameCount(options.Frames);
            var stepCount = _videoContext.GetStepCount(options.Steps);
            var progress = new StageProgress(_progressCallback, stepCount);
            var result = _videoContext.Generate(options, progress.OnStage, cancellationToken);
            _logger?.LogInformation("[FastFlowLM] Generate video complete, Size: {Width} x {Height}, Frames: {Frames}, Steps: {Steps}, Elapsed: {Elapsed:c}", options.Width, options.Height, frames, stepCount, Stopwatch.GetElapsedTime(timestamp));
            return result;
        }


        /// <summary>
        /// Generates a video with a video model.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token, a video stops between its stages.</param>
        public Task<VideoSequence> GenerateVideoAsync(GenerateVideoOptions options, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => GenerateVideo(options, cancellationToken), cancellationToken);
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
            _imageContext?.Dispose();
            _imageContext = null;
            _audioContext?.Dispose();
            _audioContext = null;
            _videoContext?.Dispose();
            _videoContext = null;
            _diffusionModelName = null;
            _model = null;
            _maxContextSize = 0;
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
                Maximum = _context?.ContextSize ?? _maxContextSize,
                BatchMaximum = _context?.MaxContextSize ?? _maxContextSize,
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

            throw new Exception($"Model '{name}' has no model.config or bundle.json (an image, music or video model) and is not in the FastFlowLM model list (a language or speech model, whose folder must be named as FastFlowLM names the model).");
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
