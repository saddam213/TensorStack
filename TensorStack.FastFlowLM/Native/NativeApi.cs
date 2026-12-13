using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// The flmapi library, a C interface over the FastFlowLM engine.
    /// </summary>
    internal static unsafe partial class NativeApi
    {
        internal const string Library = "flmapi.dll";
        internal const string LibraryName = "flmapi";
        internal const int LibraryApiVersion = 3; // FLM_API_VERSION of flmapi.h
        internal const int ErrorContextFull = -4;
        internal const int ErrorBuffer = -6;

        private static readonly object _loadLock = new object();
        private static string _libraryVersion;
        private static bool _isLibraryLoaded;

        /// <summary>
        /// Loads the native library from the backend folder and points it at the runtime files there.
        /// </summary>
        /// <param name="libraryPath">The folder the FastFlowLM runtime is installed in.</param>
        /// <returns>The FastFlowLM version the library was built from.</returns>
        internal static string LoadNativeLibrary(string libraryPath)
        {
            lock (_loadLock)
            {
                if (_isLibraryLoaded)
                    return _libraryVersion;

                var workingDirectory = Path.GetFullPath(libraryPath);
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

                var apiVersion = flm_api_version();
                if (apiVersion != LibraryApiVersion)
                    throw new Exception($"The FastFlowLM library has interface version {apiVersion}, version {LibraryApiVersion} is required. Update the FastFlowLM backend.");

                ThrowOnError(flm_set_runtime_directory(workingDirectory), "set runtime directory");
                _libraryVersion = PtrToString(flm_upstream_version());
                _isLibraryLoaded = true;
                return _libraryVersion;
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
                throw new Exception($"FastFlowLM failed to {operation}: {PtrToString(flm_last_error())}");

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
        /// What flm_chat_prefill leaves to continue from: the logits of the last token it ran, or the first response token.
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

        [LibraryImport(LibraryName)]
        internal static partial nint flm_last_error();

        [LibraryImport(LibraryName)]
        internal static partial int flm_api_version();

        [LibraryImport(LibraryName)]
        internal static partial nint flm_upstream_version();

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_set_runtime_directory(string directory);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_model_load(string modelPath, string modelInfoJson, int contextLength, out nint model);

        [LibraryImport(LibraryName)]
        internal static partial void flm_model_free(nint model);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_tokenize(nint model, string text, int* tokens, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int flm_token_text(nint model, int token, byte* text, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int flm_vocab_size(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_bos_id(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_eos_ids(nint model, int* tokens, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int flm_decode(nint model, int token, out ushort* logits, out int logitCount);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_chat_prefill(nint model, string requestJson, delegate* unmanaged[Cdecl]<nint, int> isCancelled, nint user, out ChatResult result);

        [LibraryImport(LibraryName)]
        internal static partial int flm_transcribe_supported(nint model);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_transcribe(nint model, byte* audio, int audioBytes, string language, string context, int chunkMilliseconds, delegate* unmanaged[Cdecl]<nint, nint, void> onText, delegate* unmanaged[Cdecl]<nint, int> isCancelled, nint user, byte* text, ref int count);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_whisper_load(string modelPath, string modelInfoJson, out nint whisper);

        [LibraryImport(LibraryName)]
        internal static partial void flm_whisper_free(nint whisper);

        [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int flm_whisper_transcribe(nint whisper, byte* audio, int audioBytes, string language, string prompt, int timestamps, byte* text, ref int count);

        [LibraryImport(LibraryName)]
        internal static partial int flm_context_length(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_context_capacity(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_context_clear(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_context_resize_supported(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_context_resize(nint model, int contextLength);

        [LibraryImport(LibraryName)]
        internal static partial int flm_engine_recreate(nint model, int contextLength);

        [LibraryImport(LibraryName)]
        internal static partial int flm_state_supported(nint model);

        [LibraryImport(LibraryName)]
        internal static partial int flm_state_save(nint model, int from, out nint state);

        [LibraryImport(LibraryName)]
        internal static partial int flm_state_load(nint model, nint state);

        [LibraryImport(LibraryName)]
        internal static partial void flm_state_free(nint state);
    }
}
