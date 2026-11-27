using Microsoft.Win32.SafeHandles;
using System;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    internal unsafe sealed class StableDiffusionSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public StableDiffusionSafeHandle() : base(true) { }
        /// <summary>
        /// Initializes a new instance of the <see cref="StableDiffusionSafeHandle"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <exception cref="System.Exception">Failed to create Diffusion context</exception>
        public StableDiffusionSafeHandle(StableDiffusionOptions options) : base(true)
        {
            using (var parameters = options.ToUnmanaged())
            {
                var status = NativeApi.sd_ctx_create(parameters.Handle, out NativeApi.sd_ctx_t* context);
                NativeApi.ThrowIfFailed(status, "Failed to create Diffusion context");

                SetHandle((nint)context);
                DefaultImageOptions = GetDefaultImageOptions();
                DefaultVideoOptions = GetDefaultVideoOptions();
                ThrowIfUnsupported();
            }
        }

        /// <summary>
        /// Gets the default image options.
        /// </summary>
        public GenerateImageOptions DefaultImageOptions { get; }

        /// <summary>
        /// Gets the default video options.
        /// </summary>
        public GenerateVideoOptions DefaultVideoOptions { get; }


        /// <summary>
        /// When overridden in a derived class, executes the code required to free the handle.
        /// </summary>
        protected override bool ReleaseHandle()
        {
            NativeApi.sd_ctx_free((NativeApi.sd_ctx_t*)handle);
            return true;
        }


        /// <summary>
        /// Gets the context.
        /// </summary>
        public NativeApi.sd_ctx_t* GetContext()
        {
            return (NativeApi.sd_ctx_t*)DangerousGetHandle();
        }


        /// <summary>
        /// Replaces the model configuration of the idle context, components that are unchanged stay loaded.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <exception cref="System.Exception">Failed to update Diffusion context</exception>
        public void SetModelOptions(StableDiffusionOptions options)
        {
            using (var parameters = options.ToUnmanaged())
            {
                var status = NativeApi.sd_ctx_set_model_options(GetContext(), parameters.Handle);
                NativeApi.ThrowIfFailed(status, "Failed to update Diffusion context");
            }
        }


        /// <summary>
        /// Throws if the model supports neither image nor video generation.
        /// The library creates the context without reading the model, a missing or invalid model is first found by the capability queries.
        /// </summary>
        /// <exception cref="System.Exception">Failed to load model</exception>
        private void ThrowIfUnsupported()
        {
            if (DefaultImageOptions != null || DefaultVideoOptions != null)
                return;

            var error = NativeApi.GetLastError();
            Dispose();
            throw new Exception(string.IsNullOrEmpty(error) ? "Failed to load model: image and video generation are not supported" : $"Failed to load model: {error}");
        }


        /// <summary>
        /// Gets the default image options.
        /// The library no longer exposes its defaults, the managed options mirror them.
        /// </summary>
        private GenerateImageOptions GetDefaultImageOptions()
        {
            if (!NativeApi.sd_ctx_supports_image_generation(GetContext()))
                return null;

            return new GenerateImageOptions();
        }


        /// <summary>
        /// Gets the default video options.
        /// The library no longer exposes its defaults, the managed options mirror them.
        /// </summary>
        private GenerateVideoOptions GetDefaultVideoOptions()
        {
            if (!NativeApi.sd_ctx_supports_video_generation(GetContext()))
                return null;

            return new GenerateVideoOptions();
        }
    }
}
