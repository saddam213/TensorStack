using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using TensorStack.Common;
using TensorStack.FastFlowLM.Common;
using TensorStack.LLM;
using TensorStack.LLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// A language model loaded on the NPU through the StrixFlow library.
    /// </summary>
    internal sealed unsafe class FastFlowLMContext : IDisposable
    {
        private const int MinimumContextSize = 8192;
        private readonly Action<LogLevelType, string> _logCallback;
        private readonly FastFlowLMOptions _options;
        private readonly FastFlowLMModelSafeHandle _modelHandle;
        private readonly PromptFormatter _formatter;
        private readonly FastFlowLMVocabulary _vocabulary;
        private readonly bool _isResizeSupported;
        private readonly bool _isStateSupported;
        private readonly bool _isVisionSupported;
        private readonly bool _isAudioSupported;
        private int _maxContextSize;
        private int _contextSize;
        private ushort* _logits;
        private int _logitCount;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMContext"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="modelInfo">The entry of the model in the FastFlowLM model list, as JSON.</param>
        /// <param name="defaultContextSize">The context size of the model in the model list.</param>
        /// <param name="isVisionSupported">Whether the model takes image input.</param>
        /// <param name="isAudioSupported">Whether the model takes audio input.</param>
        /// <param name="logCallback">The log callback.</param>
        public FastFlowLMContext(FastFlowLMOptions options, string modelDirectory, string modelInfo, int defaultContextSize, bool isVisionSupported, bool isAudioSupported, Action<LogLevelType, string> logCallback = null)
        {
            _options = options;
            _logCallback = logCallback;
            _isVisionSupported = isVisionSupported;
            _isAudioSupported = isAudioSupported;
            try
            {
                // Model, loaded at the first context size
                _maxContextSize = options.ContextSize > 0 ? options.ContextSize : defaultContextSize;
                if (_maxContextSize <= 0)
                    throw new Exception("The model has no context size.");

                NativeApi.ThrowOnError(NativeApi.sf_model_load(modelDirectory, modelInfo, GetContextTier(0), out var model), "load the model");
                _modelHandle = new FastFlowLMModelSafeHandle(model);
                _isResizeSupported = NativeApi.sf_context_resize_supported(model) == 1;
                _isStateSupported = NativeApi.sf_state_supported(model) == 1;
                UpdateContextSize(GetContextTier(0));

                // Vocabulary, the formatter reads the output: stop tokens, thinking and tool calls. FastFlowLM writes the prompt
                _formatter = PromptFormatter.Create(options.Template, null);
                _vocabulary = new FastFlowLMVocabulary(model, modelDirectory, _formatter);
            }
            catch (Exception)
            {
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Gets the context size that is allocated.
        /// </summary>
        public int ContextSize => _contextSize;

        /// <summary>
        /// Gets the context size the context can grow to.
        /// </summary>
        public int MaxContextSize => _maxContextSize;

        /// <summary>
        /// Gets a value indicating whether the engine grows its context in place
        /// </summary>
        public bool IsResizeSupported => _isResizeSupported;


        /// <summary>
        /// Generates text, the part of the conversation the context already holds is not evaluated again.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="tokenCallback">The callback that receives the generated text, the token count and the milliseconds per token.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public TextInput GenerateText(GenerateTextOptions options, Action<string, int, float> tokenCallback = null, CancellationToken cancellationToken = default)
        {
            var model = _modelHandle.DangerousGetHandle();

            // Prompt, rendered and evaluated by FastFlowLM
            var timestamp = Stopwatch.GetTimestamp();
            NativeApi.ChatResult prompt;
            using (var media = new MediaBuffers())
            {
                var request = ChatRequest.Create(options, _vocabulary.SanitizeMessages(options), _isVisionSupported, _isAudioSupported, media);
                cancellationToken.ThrowIfCancellationRequested();
                prompt = EvaluatePrompt(model, request, media.ToArray(), cancellationToken);
            }
            var promptTokens = prompt.PromptTokens;
            var contextTokens = prompt.ContextLength;
            _logCallback?.Invoke(LogLevelType.Debug, $"Prompt evaluated, Tokens: {promptTokens}, Reused: {prompt.CachedTokens}, Context: {contextTokens} of {_contextSize}, Elapsed: {Stopwatch.GetElapsedTime(timestamp):c}");

            // Generate
            var sampler = new TokenSampler(options);
            var decoder = _vocabulary.CreateDecoder();
            var response = new ResponseWriter(_formatter, decoder, GetResponsePrefix(prompt, decoder), promptTokens, timestamp, tokenCallback);
            var maxTokens = options.MaxLength > 0 ? options.MaxLength : int.MaxValue;
            var firstToken = prompt.FirstToken;
            var isStopped = false;
            while (response.TokenCount < maxTokens)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A prompt that ends where the response starts has its first token drawn by FastFlowLM
                var token = firstToken >= 0 ? sampler.Accept(firstToken) : sampler.Sample(_logits, _logitCount);
                firstToken = -1;
                if (_vocabulary.IsStopToken(token))
                {
                    isStopped = true;
                    break;
                }

                // Text
                response.Write(token);

                // The engine needs a free row for the token
                if (contextTokens + 1 >= _contextSize && !GrowContext(contextTokens + 1))
                {
                    _logCallback?.Invoke(LogLevelType.Warn, $"Generation stopped, the context size of {_contextSize} tokens is full.");
                    break;
                }

                // Next
                NativeApi.ThrowOnError(NativeApi.sf_decode(model, token, out _logits, out _logitCount), "evaluate a token");
                contextTokens++;
            }

            // Result
            return response.Complete(isStopped);
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _logits = null;
            _logitCount = 0;
            _modelHandle?.Dispose();
        }


        /// <summary>
        /// Evaluates the prompt. The context grows until the prompt fits and keeps its size.
        /// </summary>
        /// <param name="model">The native model.</param>
        /// <param name="request">The request.</param>
        /// <param name="media">The image and audio buffers the request refers to, pinned.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private NativeApi.ChatResult EvaluatePrompt(nint model, string request, NativeApi.Media[] media, CancellationToken cancellationToken)
        {
            using (var callback = new NativeCallback(cancellationToken))
            {
                while (true)
                {
                    int result;
                    NativeApi.ChatResult prompt;
                    fixed (NativeApi.Media* mediaPtr = media)
                    {
                        result = NativeApi.sf_chat_prefill(model, request, mediaPtr, media.Length, NativeCallback.IsCancelled, callback.User, out prompt);
                    }
                    _logits = prompt.Logits;
                    _logitCount = prompt.LogitCount;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (result >= 0)
                        return prompt;

                    if (result != NativeApi.ErrorContextFull || _contextSize >= _maxContextSize)
                        NativeApi.ThrowOnError(result, "evaluate the prompt");

                    // PromptTokens leaves out the images and audio: grow at least to its tier and at least one growth step, so they fit on a later try
                    var nextSize = Math.Min(_contextSize + GetGrowthSize(), _maxContextSize);
                    ResizeContext(Math.Max(nextSize, GetContextTier(prompt.PromptTokens)));
                }
            }
        }


        /// <summary>
        /// Gets the text the response starts with. The tokens FastFlowLM fed after the prompt open the response
        /// </summary>
        /// <param name="prompt">The evaluated prompt.</param>
        /// <param name="decoder">The decoder of the response.</param>
        private static string GetResponsePrefix(NativeApi.ChatResult prompt, TokenVocabulary.TokenDecoder decoder)
        {
            if (prompt.ThinkingOpen != 0)
                return TokenVocabulary.ThinkStart;

            var preamble = new StringBuilder();
            for (int i = 0; i < prompt.PreambleCount; i++)
            {
                preamble.Append(decoder.Decode(prompt.Preamble[i]));
            }
            return preamble.ToString().Contains(TokenVocabulary.ThinkEnd.Trim(), StringComparison.Ordinal) ? string.Empty : preamble.ToString();
        }


        /// <summary>
        /// Grows the context the generation has filled to the next size.
        /// </summary>
        /// <param name="tokens">The number of tokens the context has to hold.</param>
        /// <returns><c>true</c> when the context has room for the next token.</returns>
        private bool GrowContext(int tokens)
        {
            if (_contextSize >= _maxContextSize)
                return false;

            // A conversation that can not be moved would be lost here
            if (!_isResizeSupported && !_isStateSupported)
                return false;

            return ResizeContext(GetContextTier(tokens)) && tokens < _contextSize;
        }


        /// <summary>
        /// Grows the context to a size. An engine that grows in place keeps its rows, for the others the conversation is rebuilt
        /// </summary>
        /// <param name="contextSize">The context size.</param>
        /// <returns><c>true</c> when the context holds the evaluated conversation, <c>false</c> when it is empty.</returns>
        private bool ResizeContext(int contextSize)
        {
            if (contextSize <= _contextSize)
                return true;

            var model = _modelHandle.DangerousGetHandle();
            var timestamp = Stopwatch.GetTimestamp();
            var previousSize = _contextSize;
            var tokens = NativeApi.sf_context_length(model);
            if (_isResizeSupported)
            {
                NativeApi.ThrowOnError(NativeApi.sf_context_resize(model, contextSize), "grow the context");
                UpdateContextSize(contextSize);
                _logCallback?.Invoke(LogLevelType.Info, $"Context resized in place, Context Size: {_contextSize}, Previous: {previousSize}, Tokens: {tokens}, Elapsed: {Stopwatch.GetElapsedTime(timestamp):c}");
                return true;
            }

            // The logits belong to the engine that is replaced, the caller samples before it moves the context
            _logits = null;
            _logitCount = 0;
            var state = default(FastFlowLMStateSafeHandle);
            try
            {
                if (_isStateSupported && tokens > 0)
                {
                    NativeApi.ThrowOnError(NativeApi.sf_state_save(model, 0, out var saved), "save the context");
                    state = new FastFlowLMStateSafeHandle(saved);
                }

                NativeApi.ThrowOnError(NativeApi.sf_engine_recreate(model, contextSize), "resize the context");
                UpdateContextSize(contextSize);

                var isRestored = state != null && NativeApi.sf_state_load(model, state.DangerousGetHandle()) == tokens;
                if (state != null && !isRestored)
                    NativeApi.ThrowOnError(NativeApi.sf_context_clear(model), "clear the context");

                _logCallback?.Invoke(LogLevelType.Info, $"Context resized, Context Size: {_contextSize}, Previous: {previousSize}, Tokens: {(isRestored ? tokens : 0)}, Elapsed: {Stopwatch.GetElapsedTime(timestamp):c}");
                return isRestored;
            }
            finally
            {
                state?.Dispose();
            }
        }


        /// <summary>
        /// Reads the context size the engine has, it can be lower than the size that was asked for.
        /// </summary>
        /// <param name="requestedSize">The context size that was asked for.</param>
        private void UpdateContextSize(int requestedSize)
        {
            _contextSize = NativeApi.ThrowOnError(NativeApi.sf_context_capacity(_modelHandle.DangerousGetHandle()), "read the context size");
            if (_contextSize < requestedSize)
            {
                // The model holds less than its catalogue says, this is its limit
                _logCallback?.Invoke(LogLevelType.Info, $"Context size limited by the model, Context Size: {_contextSize}, Requested: {requestedSize}");
                _maxContextSize = _contextSize;
            }
        }


        /// <summary>
        /// Gets the number of tokens the context grows by.
        /// </summary>
        private int GetGrowthSize()
        {
            return _options.ContextGrowthSize > 0 ? _options.ContextGrowthSize : _maxContextSize;
        }


        /// <summary>
        /// Gets the context size to allocate for a number of tokens.
        /// </summary>
        /// <param name="tokens">The number of tokens in use.</param>
        private int GetContextTier(int tokens)
        {
            var initialSize = _options.InitialContextSize > 0 ? Math.Max(_options.InitialContextSize, MinimumContextSize) : 0;
            return ContextTiers.GetSize(tokens, initialSize, _options.ContextGrowthSize, _maxContextSize);
        }
    }
}
