using Microsoft.Win32.SafeHandles;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// Owns a native sf_model: tokenizer, engine and NPU device of one loaded model.
    /// </summary>
    internal sealed class FastFlowLMModelSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMModelSafeHandle"/> class.
        /// </summary>
        /// <param name="model">The native model.</param>
        public FastFlowLMModelSafeHandle(nint model) : base(true)
        {
            SetHandle(model);
        }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sf_model_free(handle);
            return true;
        }
    }


    /// <summary>
    /// Owns a native sf_whisper: one loaded Whisper speech recognition model.
    /// </summary>
    internal sealed class FastFlowLMWhisperSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMWhisperSafeHandle"/> class.
        /// </summary>
        /// <param name="whisper">The native Whisper model.</param>
        public FastFlowLMWhisperSafeHandle(nint whisper) : base(true)
        {
            SetHandle(whisper);
        }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sf_whisper_free(handle);
            return true;
        }
    }


    /// <summary>
    /// Owns a native sf_image: the weights, kernels and NPU contexts of one loaded image, audio or video model.
    /// </summary>
    internal sealed class FastFlowLMImageSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMImageSafeHandle"/> class.
        /// </summary>
        /// <param name="image">The native image model.</param>
        public FastFlowLMImageSafeHandle(nint image) : base(true)
        {
            SetHandle(image);
        }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sf_image_free(handle);
            return true;
        }
    }


    /// <summary>
    /// Owns a native sf_saved_state: one saved context of an engine.
    /// </summary>
    internal sealed class FastFlowLMStateSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMStateSafeHandle"/> class.
        /// </summary>
        /// <param name="state">The native state.</param>
        public FastFlowLMStateSafeHandle(nint state) : base(true)
        {
            SetHandle(state);
        }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sf_state_free(handle);
            return true;
        }
    }
}
