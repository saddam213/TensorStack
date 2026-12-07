using Microsoft.Win32.SafeHandles;
using System;
using System.Runtime.InteropServices.Marshalling;

namespace TensorStack.StableDiffusionCpp.Native
{
    /// <summary>
    /// Owns a native DGL (Diffusion Graph Language) context.
    /// The context caches the models its scripts load, so repeated runs reuse them.
    /// </summary>
    internal unsafe sealed class DiffusionGraphSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly NativeApi.sd_generation_progress_cb_t _progressCallback;

        public DiffusionGraphSafeHandle() : base(true) { }
        /// <summary>
        /// Initializes a new instance of the <see cref="DiffusionGraphSafeHandle"/> class.
        /// </summary>
        /// <param name="threads">The thread count, values below 1 keep the library default.</param>
        /// <param name="progressCallback">The progress callback, kept alive with the handle, previews are not requested.</param>
        /// <exception cref="System.Exception">Failed to create DGL context</exception>
        public DiffusionGraphSafeHandle(int threads, NativeApi.sd_generation_progress_cb_t progressCallback) : base(true)
        {
            var context = NativeApi.sd_dgl_ctx_create();
            if (context == null)
                throw new Exception($"Failed to create DGL context: {NativeApi.GetLastError()}");

            SetHandle((nint)context);
            Set("embed_metadata", "off");
            if (threads > 0)
                Set("n_threads", threads.ToString());

            _progressCallback = progressCallback;
            NativeApi.ThrowIfFailed(NativeApi.sd_dgl_ctx_set_progress_callback(context, _progressCallback, null, null), "Failed to set DGL progress callback");
        }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sd_dgl_ctx_free((NativeApi.sd_dgl_ctx_t*)handle);
            return true;
        }


        /// <summary>
        /// Gets the context.
        /// </summary>
        public NativeApi.sd_dgl_ctx_t* GetContext()
        {
            return (NativeApi.sd_dgl_ctx_t*)DangerousGetHandle();
        }


        /// <summary>
        /// Sets a context option, the context must be idle.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        /// <exception cref="System.Exception">Failed to set DGL option</exception>
        public void Set(string key, string value)
        {
            if (!NativeApi.sd_dgl_ctx_set(GetContext(), key, value))
                throw new Exception($"Failed to set DGL option '{key}': {NativeApi.GetLastError()}");
        }


        /// <summary>
        /// Checks the syntax and types of a script that takes tensor inputs, no models are loaded.
        /// </summary>
        /// <param name="source">The script source.</param>
        public static void Check(string source)
        {
            NativeApi.ThrowIfFailed(NativeApi.sd_dgl_check(source, true), "Failed to compile DGL script");
        }


        /// <summary>
        /// Runs a script with a single tensor input and returns one of its output tensors.
        /// </summary>
        /// <param name="source">The script source.</param>
        /// <param name="inputName">The name of the tensor parameter of <c>fn main</c>.</param>
        /// <param name="input">The input tensor, borrowed.</param>
        /// <param name="outputName">The name of the output tensor.</param>
        /// <returns>The output tensor, the caller must free it with sd_tensor_free, or <c>null</c> if the run was cancelled.</returns>
        /// <exception cref="System.Exception">DGL script has no output</exception>
        public NativeApi.sd_tensor_t* Run(string source, string inputName, NativeApi.sd_tensor_t* input, string outputName)
        {
            var unmanagedName = Utf8StringMarshaller.ConvertToUnmanaged(inputName);
            try
            {
                var unmanagedInput = new NativeApi.sd_dgl_input_t
                {
                    name = unmanagedName,
                    kind = NativeApi.sd_dgl_input_kind_t.SD_DGL_INPUT_TENSOR,
                    tensor = input
                };
                var status = NativeApi.sd_dgl_run(GetContext(), source, &unmanagedInput, 1, out NativeApi.sd_dgl_result_t* result);
                if (status == NativeApi.sd_status_t.SD_STATUS_CANCELLED)
                    return null;

                NativeApi.ThrowIfFailed(status, "Failed to run DGL script");
                try
                {
                    var output = NativeApi.sd_dgl_result_tensor(result, outputName);
                    if (output == null)
                        throw new Exception($"DGL script has no output '{outputName}'");

                    return NativeApi.sd_tensor_retain(output);
                }
                finally
                {
                    NativeApi.sd_dgl_result_free(result);
                }
            }
            finally
            {
                Utf8StringMarshaller.Free(unmanagedName);
            }
        }


        /// <summary>
        /// Requests cancellation of the current run, an idle context ignores it.
        /// </summary>
        public void Cancel()
        {
            if (IsInvalid || IsClosed)
                return;

            NativeApi.sd_dgl_ctx_cancel(GetContext());
        }
    }
}
