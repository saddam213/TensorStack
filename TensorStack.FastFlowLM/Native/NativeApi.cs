using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// The StrixFlow library, a C interface over the FastFlowLM engine.
    /// </summary>
    internal static unsafe partial class NativeApi
    {
        internal const string LibraryFile = "StrixFlow.dll";
        internal const string LibraryName = "StrixFlow";
        internal const int LibraryApiVersion = 10; // SF_API_VERSION of StrixFlow.h
        internal const string UpstreamVersion = "1.0.16"; // the FastFlowLM release StrixFlow.dll is built against and FastFlowLMBackend installs
        internal const int ModelNone = 0; // sf_model_kind's SF_MODEL_*
        internal const int ModelImage = 1;
        internal const int ModelAudio = 2;
        internal const int ModelVideo = 3;
        internal const int MediaRgb8 = 1;
        internal const int MediaPcm = 2;
        internal const int ErrorContextFull = -4;
        internal const int ErrorBuffer = -6;
        internal const int ErrorCancelled = -7;

        private static readonly object _loadLock = new object();
        private static string _upstreamVersion;
        private static bool _isLibraryLoaded;

        /// <summary>
        /// Loads the native library from the backend folder and points it at the runtime files there.
        /// </summary>
        /// <param name="runtimeDirectory">The folder the FastFlowLM runtime is installed in.</param>
        /// <returns>The FastFlowLM version the library was built from.</returns>
        internal static string LoadNativeLibrary(string runtimeDirectory)
        {
            lock (_loadLock)
            {
                if (_isLibraryLoaded)
                    return _upstreamVersion;

                var workingDirectory = Path.GetFullPath(runtimeDirectory);
                var libraryFile = Path.Combine(workingDirectory, $"{LibraryName}.dll");
                if (!File.Exists(libraryFile))
                    throw new Exception($"Failed to find the FastFlowLM library: {libraryFile}");

                var currentDirectory = Environment.CurrentDirectory;
                try
                {
                    Environment.CurrentDirectory = workingDirectory;
                    if (!NativeLibrary.TryLoad(libraryFile, out _))
                        throw new Exception($"Failed to load the FastFlowLM library: {libraryFile}");
                }
                finally
                {
                    Environment.CurrentDirectory = currentDirectory;
                }

                var apiVersion = sf_api_version();
                if (apiVersion != LibraryApiVersion)
                    throw new Exception($"The FastFlowLM library has interface version {apiVersion}, version {LibraryApiVersion} is required. Update the FastFlowLM backend.");

                // The engine libraries of the runtime are FastFlowLM's of one release: the library must be built against it
                var upstreamVersion = PtrToString(sf_upstream_version());
                if (upstreamVersion != UpstreamVersion)
                    throw new Exception($"The FastFlowLM library is built against FastFlowLM {upstreamVersion}, the runtime is {UpstreamVersion}. Reinstall the FastFlowLM backend.");

                ThrowOnError(sf_set_runtime_directory(workingDirectory), "set runtime directory");
                _upstreamVersion = upstreamVersion;
                _isLibraryLoaded = true;
                return _upstreamVersion;
            }
        }


        /// <summary>
        /// Throws the last native error when the result is an error.
        /// </summary>
        /// <param name="result">The result of a native call.</param>
        /// <param name="operation">What the call was doing, for the message.</param>
        /// <returns>The result.</returns>
        internal static int ThrowOnError(int result, string operation)
        {
            if (result < 0)
                throw new Exception($"FastFlowLM failed to {operation}: {PtrToString(sf_last_error())}");

            return result;
        }


        /// <summary>
        /// Converts a native UTF8 string.
        /// </summary>
        /// <param name="pointer">The pointer.</param>
        internal static string PtrToString(nint pointer)
        {
            return pointer == nint.Zero ? string.Empty : Marshal.PtrToStringUTF8(pointer);
        }


        /// <summary>
        /// What sf_chat_prefill leaves to continue from: the logits of the last token it ran, or the first response token.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ChatResult
        {
            public int PromptTokens;
            public int CachedTokens;
            public int ContextLength;
            public int FirstToken;
            public int PreambleCount;
            public int LogitCount;
            public int ThinkingOpen;
            public int* Preamble;
            public ushort* Logits;
        }


        /// <summary>
        /// An image or audio clip as a buffer (sf_media): Kind is MediaRgb8 for Height rows of Width x 3 bytes, or MediaPcm for
        /// Frames x Channels interleaved float samples at SampleRate.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Media
        {
            public int Kind;
            public void* Data;
            public long Bytes;
            public int Width;
            public int Height;
            public int Frames;
            public int Channels;
            public int SampleRate;
        }


        /// <summary>
        /// How the denoising steps of an image, song or video are sampled (sf_sampling), all zero is the model as it is distilled or tuned:
        /// the negative prompt (UTF-8, null for the model's empty condition), the guidance scale (0 for the model's, up to 1 for none), SF_SAMPLER_*
        /// and SF_SCHEDULER_*.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Sampling
        {
            public byte* Negative;
            public float Guidance;
            public int Sampler;
            public int Scheduler;
        }


        /// <summary>
        /// One image for sf_image_generate: the output is Width x Height pixels, Reference is null for text to image
        /// or the ReferenceCount images of Width x Height x 3 RGB8 an edit starts from, one after the other. StartImage is null,
        /// or the Width x Height x 3 RGB8 picture an image to image starts from and Strength how much of it is made anew.
        /// Mask is null, or Width x Height bytes (255 made anew, 0 kept) with a StartImage.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ImageRequest
        {
            public byte* Prompt;
            public int Width;
            public int Height;
            public int Steps;
            public ulong Seed;
            public byte* Reference;
            public int ReferenceCount;
            public Sampling Sampling;
            public byte* StartImage;
            public float Strength;
            public byte* Mask;
        }


        /// <summary>
        /// One song for sf_audio_generate: the caption and lyrics (UTF-8, null or empty lyrics for an instrumental), the lyrics'
        /// language code, the length in seconds, and the optional bpm (0), key and time signature (null).
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct AudioRequest
        {
            public byte* Caption;
            public byte* Lyrics;
            public byte* Language;
            public float Seconds;
            public int Bpm;
            public byte* Keyscale;
            public byte* TimeSignature;
            public int Steps;
            public ulong Seed;
            public Sampling Sampling;
        }


        /// <summary>
        /// One video for sf_video_generate: the prompt (UTF-8), Width x Height pixels, the frame count (the model's first frames plus
        /// a multiple of its frame step), the frame rate the frames are timed at (0 for the model's) and the steps (0 for the model's).
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct VideoRequest
        {
            public byte* Prompt;
            public int Width;
            public int Height;
            public int Frames;
            public float FrameRate;
            public int Steps;
            public ulong Seed;
            public Sampling Sampling;
        }

        [LibraryImport(LibraryName)]
        internal static partial nint sf_last_error();

        [LibraryImport(LibraryName)]
        internal static partial int sf_api_version();

        [LibraryImport(LibraryName)]
        internal static partial nint sf_upstream_version();

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_set_runtime_directory(string directory);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_model_load(string modelPath, string modelInfoJson, int contextLength, out nint model);

        [LibraryImport(LibraryName)]
        internal static partial void sf_model_free(nint model);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_tokenize(nint model, string text, int* tokens, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_token_text(nint model, int token, byte* text, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_vocab_size(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_bos_id(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_eos_ids(nint model, int* tokens, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_decode(nint model, int token, out ushort* logits, out int logitCount);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_chat_prefill(nint model, string requestJson, Media* media, int mediaCount, delegate* unmanaged[Cdecl]<nint, int> isCancelled, nint user, out ChatResult result);

        [LibraryImport(LibraryName)]
        internal static partial int sf_transcribe_supported(nint model);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_transcribe(nint model, Media* audio, string language, string context, int chunkMilliseconds, delegate* unmanaged[Cdecl]<nint, nint, void> onText, delegate* unmanaged[Cdecl]<nint, int> isCancelled, nint user, byte* text, ref int count);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_whisper_load(string modelPath, string modelInfoJson, out nint whisper);

        [LibraryImport(LibraryName)]
        internal static partial void sf_whisper_free(nint whisper);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_whisper_transcribe(nint whisper, Media* audio, string language, string prompt, int timestamps, byte* text, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_context_length(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_context_capacity(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_context_clear(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_context_resize_supported(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_context_resize(nint model, int contextLength);

        [LibraryImport(LibraryName)]
        internal static partial int sf_engine_recreate(nint model, int contextLength);

        [LibraryImport(LibraryName)]
        internal static partial int sf_state_supported(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int sf_state_save(nint model, int from, out nint state);

        [LibraryImport(LibraryName)]
        internal static partial int sf_state_load(nint model, nint state);

        [LibraryImport(LibraryName)]
        internal static partial void sf_state_free(nint state);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_image_load_paths(string modelPath, string kernelsPath, nint* componentPaths, int count, int memory, out nint image);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_model_kind(string modelPath);

        [LibraryImport(LibraryName)]
        internal static partial void sf_image_free(nint image);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_sizes(nint image, int edit, int* sizes, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_default_steps(nint image);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_max_steps(nint image);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_max_prompt_tokens(nint image);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_sampling_info(nint image, out float guidance, out int flags);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int sf_image_tokenize(nint image, string prompt, int* tokens, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_limits(nint image, out int step, out int minSide, out int maxTokens);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_size_supported(nint image, int width, int height, int edit);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_set_loras(nint image, byte** paths, float* strengths, int count, out int merged, out int skipped);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_preview(nint image, byte* rgb, ref int count, out int width, out int height);

        [LibraryImport(LibraryName)]
        internal static partial int sf_image_generate(nint image, ImageRequest* request, delegate* unmanaged[Cdecl]<nint, int, int, nint, int> onProgress, nint user, byte* rgb, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_audio_info(nint model, out int sampleRate, out int channels, out float maxSeconds);

        [LibraryImport(LibraryName)]
        internal static partial int sf_audio_generate(nint model, AudioRequest* request, delegate* unmanaged[Cdecl]<nint, int, int, nint, int> onProgress, nint user, float* samples, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int sf_video_info(nint model, out int firstFrames, out int frameStep, out int maxTokens, out float frameRate);

        [LibraryImport(LibraryName)]
        internal static partial int sf_video_generate(nint model, VideoRequest* request, delegate* unmanaged[Cdecl]<nint, int, int, nint, int> onProgress, nint user, byte* rgb, ref int count);
    }
}
