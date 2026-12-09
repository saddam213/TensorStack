using System;
using System.IO;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Media.Image;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    internal sealed unsafe class StableDiffusionContext : IDisposable
    {
        private const string StageInitialize = "initialize";
        private const string StageExecuting = "executing";
        private const string StageLoading = "loading";
        private const string StagePreparing = "preparing";
        private const string StageSampling = "sampling";
        private const string StageTiling = "tiling";
        private const string StageUpscaling = "upscaling";
        private const string SubkeyInitialize = "Initialize";
        private const string SubkeyComponents = "Components";
        private const string DetailImage = "image";
        private const string DetailVideo = "video";
        private const string DetailFrames = "frames";
        private readonly NativeApi.sd_log_cb_t _unmanagedLogCallback;
        private readonly NativeApi.sd_generation_progress_cb_t _unmanagedGenerationCallback;
        private readonly NativeApi.sd_prompt_image_cb_t _unmanagedPromptImageCallback;
        private readonly Action<LogLevelType, string> _logCallback;
        private readonly Action<PipelineProgress> _progressCallback;
        private readonly StableDiffusionSafeHandle _stableDiffusionHandle;
        private readonly UpscaleContext _upscaleContext;
        private readonly StableDiffusionOptions _stableDiffusionOptions;
        private readonly UpscaleOptions _upscaleOptions;
        private NativeApi.sd_tensor_t* _promptImageTensor;
        private string _stage;
        private string _detail;
        private int _value;
        private int _maximum;
        private bool _isSampling;

        /// <summary>
        /// Initializes a new instance of the <see cref="StableDiffusionContext"/> class.
        /// </summary>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logCallback">The log callback.</param>
        private StableDiffusionContext(Action<PipelineProgress> progressCallback = null, Action<LogLevelType, string> logCallback = null)
        {
            _logCallback = logCallback;
            _progressCallback = progressCallback;
            _unmanagedLogCallback = OnLogCallback;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="StableDiffusionContext"/> class.
        /// </summary>
        /// <param name="options">The StableDiffusion options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logCallback">The log callback.</param>
        public StableDiffusionContext(StableDiffusionOptions options, Action<PipelineProgress> progressCallback = null, Action<LogLevelType, string> logCallback = null)
            : this(progressCallback, logCallback)
        {
            try
            {
                _stableDiffusionOptions = options;
                InitializeCallbacks();
                _unmanagedGenerationCallback = OnGenerationCallback;
                _unmanagedPromptImageCallback = OnPromptImageCallback;
                BeginStage(StageInitialize);
                _stableDiffusionHandle = new StableDiffusionSafeHandle(_stableDiffusionOptions);
                SetProgressCallback();
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                ResetState();
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="StableDiffusionContext"/> class.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logCallback">The log callback.</param>
        public StableDiffusionContext(UpscaleOptions options, Action<PipelineProgress> progressCallback = null, Action<LogLevelType, string> logCallback = null)
            : this(progressCallback, logCallback)
        {
            try
            {
                _upscaleOptions = options;
                InitializeCallbacks();
                BeginStage(StageInitialize);
                _upscaleContext = new UpscaleContext(_upscaleOptions);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                ResetState();
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="StableDiffusionContext"/> class.
        /// </summary>
        /// <param name="stableDiffusionOptions">The StableDiffusion options.</param>
        /// <param name="upscaleOptions">The upscale options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logCallback">The log callback.</param>
        public StableDiffusionContext(StableDiffusionOptions stableDiffusionOptions, UpscaleOptions upscaleOptions, Action<PipelineProgress> progressCallback = null, Action<LogLevelType, string> logCallback = null)
            : this(stableDiffusionOptions, progressCallback, logCallback)
        {
            try
            {
                _upscaleOptions = upscaleOptions;
                BeginStage(StageInitialize);
                _upscaleContext = new UpscaleContext(_upscaleOptions);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                ResetState();
            }
        }

        /// <summary>
        /// Gets the default image options.
        /// </summary>
        public GenerateImageOptions DefaultImageOptions => _stableDiffusionHandle?.DefaultImageOptions;

        /// <summary>
        /// Gets the default video options.
        /// </summary>
        public GenerateVideoOptions DefaultVideoOptions => _stableDiffusionHandle?.DefaultVideoOptions;

        /// <summary>
        /// Determines whether the context supports image generation.
        /// </summary>
        public bool IsImageGenerationSupported()
        {
            return _stableDiffusionHandle?.DefaultImageOptions != null;
        }

        /// <summary>
        /// Determines whether the context supports video generation.
        /// </summary>
        public bool IsVideoGenerationSupported()
        {
            return _stableDiffusionHandle?.DefaultVideoOptions != null;
        }

        /// <summary>
        /// Determines whether image upscale is supported.
        /// </summary>
        public bool IsImageUpscaleSupported()
        {
            return _upscaleContext?.IsImageUpscaleSupported() ?? false;
        }

        /// <summary>
        /// Determines whether video upscale is supported.
        /// </summary>
        public bool IsVideoUpscaleSupported()
        {
            return _upscaleContext?.IsVideoUpscaleSupported() ?? false;
        }


        /// <summary>
        /// Replaces the model configuration, components that are unchanged stay loaded.
        /// The backend, memory and preview settings of the context are kept.
        /// </summary>
        /// <param name="options">The StableDiffusion options.</param>
        public void Reload(StableDiffusionOptions options)
        {
            ArgumentNullException.ThrowIfNull(_stableDiffusionHandle);
            _stableDiffusionHandle.SetModelOptions(options);
        }


        /// <summary>
        /// Generates an image with the specified options.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The image, or <c>null</c> if the generation was cancelled.</returns>
        public ImageTensor Generate(GenerateImageOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(_stableDiffusionHandle);

            var context = _stableDiffusionHandle.GetContext();
            NativeApi.sd_cancel_generation(context, CancelType.Reset.ToUnmanaged());
            using (var parameters = options.ToUnmanaged())
            using (cancellationToken.Register(() => GenerateCancel(CancelType.Immediate)))
            {
                try
                {
                    NativeApi.sd_set_prompt_image_callback(context, _unmanagedPromptImageCallback, null);
                    var status = NativeApi.sd_generate_image(context, parameters.Handle, out NativeApi.sd_result_t* unmanagedResult);
                    if (status == NativeApi.sd_status_t.SD_STATUS_CANCELLED)
                        return null;

                    NativeApi.ThrowIfFailed(status, "Failed to generate image");
                    try
                    {
                        if (NativeApi.sd_result_get_image_count(unmanagedResult) == 0)
                            return null;

                        var unmanagedImage = NativeApi.sd_result_get_image(unmanagedResult, 0);
                        if (IsImageUpscaleSupported())
                        {
                            BeginStage(StageUpscaling, DetailImage);
                            return _upscaleContext.UpscaleImage(unmanagedImage, options.UpscaleOptions, OnUpscaleProgress, cancellationToken);
                        }

                        return NativeApiExtensions.ToImageTensor(unmanagedImage);
                    }
                    finally
                    {
                        NativeApi.sd_result_free(unmanagedResult);
                    }
                }
                finally
                {
                    ResetState();
                    NativeApi.sd_set_prompt_image_callback(context, null, null);
                    FreePromptImage();
                }
            }
        }


        /// <summary>
        /// Generates a video with the specified options.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The video, or <c>null</c> if the generation was cancelled.</returns>
        public VideoSequence Generate(GenerateVideoOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(_stableDiffusionHandle);

            var context = _stableDiffusionHandle.GetContext();
            NativeApi.sd_cancel_generation(context, CancelType.Reset.ToUnmanaged());
            using (var parameters = options.ToUnmanaged())
            using (cancellationToken.Register(() => GenerateCancel(CancelType.Immediate)))
            {
                try
                {
                    NativeApi.sd_set_prompt_image_callback(context, _unmanagedPromptImageCallback, null);
                    var status = NativeApi.sd_generate_video(context, parameters.Handle, out NativeApi.sd_result_t* unmanagedResult);
                    if (status == NativeApi.sd_status_t.SD_STATUS_CANCELLED)
                        return null;

                    NativeApi.ThrowIfFailed(status, "Failed to generate video");
                    try
                    {
                        var unmanagedFrameCount = checked((int)NativeApi.sd_result_get_image_count(unmanagedResult));
                        if (unmanagedFrameCount <= 0)
                            return null;

                        var unmanagedFps = NativeApi.sd_result_get_fps(unmanagedResult);
                        var unmanagedAudio = NativeApi.sd_result_get_audio(unmanagedResult);
                        var managedVideo = default(ImageTensor[]);
                        var managedAudio = unmanagedAudio == null ? default : unmanagedAudio[0].ToManaged();
                        if (IsImageUpscaleSupported())
                        {
                            BeginStage(StageUpscaling, DetailFrames);
                            managedVideo = _upscaleContext.UpscaleFrames(unmanagedResult, _upscaleContext.DefaultImageOptions, OnUpscaleProgress, cancellationToken);
                        }
                        else
                        {
                            // Reading the frames one by one avoids packing them into a single video tensor
                            managedVideo = new ImageTensor[unmanagedFrameCount];
                            for (int i = 0; i < unmanagedFrameCount; i++)
                            {
                                managedVideo[i] = NativeApiExtensions.ToImageTensor(NativeApi.sd_result_get_image(unmanagedResult, (nuint)i));
                            }
                        }
                        if (IsVideoUpscaleSupported())
                        {
                            BeginStage(StageUpscaling, DetailVideo);
                            managedVideo = _upscaleContext.UpscaleVideo(managedVideo, options.UpscaleOptions, OnUpscaleProgress, cancellationToken);
                        }
                        return new VideoSequence(managedVideo, unmanagedFps, managedAudio);
                    }
                    finally
                    {
                        NativeApi.sd_result_free(unmanagedResult);
                    }
                }
                finally
                {
                    ResetState();
                    NativeApi.sd_set_prompt_image_callback(context, null, null);
                    FreePromptImage();
                }
            }
        }


        /// <summary>
        /// Upscales the specified image.
        /// </summary>
        /// <param name="image">The image.</param>
        public ImageTensor Upscale(ImageTensor image, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(_upscaleContext);
            try
            {
                BeginStage(StageUpscaling, DetailImage);
                return _upscaleContext.UpscaleImage(image, options, OnUpscaleProgress, cancellationToken);
            }
            finally
            {
                ResetState();
            }
        }


        /// <summary>
        /// Upscales the specified video frames.
        /// </summary>
        /// <param name="videoFrames">The video frames.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.ArgumentNullException"></exception>
        public ImageTensor[] Upscale(ImageTensor[] videoFrames, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(_upscaleContext);
            try
            {
                BeginStage(StageUpscaling, DetailFrames);
                return _upscaleContext.UpscaleFrames(videoFrames, options, OnUpscaleProgress, cancellationToken);
            }
            finally
            {
                ResetState();
            }
        }


        /// <summary>
        /// Upscales the specified video sequence.
        /// </summary>
        /// <param name="videoSequence">The video sequence.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public VideoSequence Upscale(VideoSequence videoSequence, UpscaleVideoOptions options = default, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(_upscaleContext);
            try
            {
                BeginStage(StageUpscaling, DetailVideo);
                return _upscaleContext.UpscaleVideo(videoSequence, options, OnUpscaleProgress, cancellationToken);
            }
            finally
            {
                ResetState();
            }
        }


        /// <summary>
        /// Initializes the callbacks.
        /// </summary>
        private void InitializeCallbacks()
        {
            NativeApi.sd_set_log_callback(_unmanagedLogCallback, null, false);
        }


        /// <summary>
        /// Registers the generation progress callback on the context, the preview frames arrive with the sampling steps.
        /// The library copies the options, so the preview mode is freed once registered.
        /// </summary>
        /// <exception cref="System.Exception">Failed to set progress callback</exception>
        private void SetProgressCallback()
        {
            var mode = Utf8StringMarshaller.ConvertToUnmanaged(_stableDiffusionOptions.PreviewType.ToUnmanaged());
            try
            {
                var options = new NativeApi.sd_progress_options_t
                {
                    console_progress = false,
                    preview = new NativeApi.sd_preview_options_t
                    {
                        mode = mode,
                        interval = _stableDiffusionOptions.PreviewInterval,
                        denoised = !_stableDiffusionOptions.IsPreviewNoisy,
                        noisy = _stableDiffusionOptions.IsPreviewNoisy
                    }
                };
                var status = NativeApi.sd_ctx_set_progress_callback(_stableDiffusionHandle.GetContext(), _unmanagedGenerationCallback, null, &options);
                NativeApi.ThrowIfFailed(status, "Failed to set progress callback");
            }
            finally
            {
                Utf8StringMarshaller.Free(mode);
            }
        }


        /// <summary>
        /// Disposes the callbacks.
        /// </summary>
        private void DisposeCallbacks()
        {
            NativeApi.sd_set_log_callback(null, null, false);
            if (_unmanagedGenerationCallback != null && _stableDiffusionHandle != null)
                NativeApi.sd_ctx_set_progress_callback(_stableDiffusionHandle.GetContext(), null, null, null);
        }


        /// <summary>
        /// Cancel generation.
        /// </summary>
        /// <param name="cancelType">Type of the cancel.</param>
        private void GenerateCancel(CancelType cancelType)
        {
            ResetState();
            NativeApi.sd_cancel_generation(_stableDiffusionHandle.GetContext(), cancelType.ToUnmanaged());
        }


        /// <summary>
        /// Called when unmanaged log is emitted.
        /// </summary>
        /// <param name="level">The level.</param>
        /// <param name="text">The text.</param>
        /// <param name="data">The data.</param>
        private void OnLogCallback(NativeApi.sd_log_level_t level, byte* text, void* data)
        {
            try
            {
                _logCallback?.Invoke(level.ToManaged(), Utf8StringMarshaller.ConvertToManaged(text)?.Trim('\r', '\n'));
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
        }


        /// <summary>
        /// Called when an image upscale tile, an upscaled frame or a video upscale window completes.
        /// </summary>
        /// <param name="completed">The completed tiles, frames or windows.</param>
        /// <param name="total">The total tiles, frames or windows.</param>
        private void OnUpscaleProgress(int completed, int total)
        {
            ReportProgress(completed, total, 0);
        }


        /// <summary>
        /// Called when generation progress is emitted, sets the current stage and reports it.
        /// Loading is reported as loading components without changing the stage, tile counts are reported against the current stage,
        /// a sampling step carries its elapsed time and preview frames.
        /// A model is prepared each time it runs: before sampling it is the text encoder, so preparing reports the prompt encoding;
        /// from sampling on it is the transformer or a decoder, whose own stage is reported, so it is skipped.
        /// </summary>
        /// <param name="progress">The generation progress data, borrowed for the duration of the callback.</param>
        /// <param name="data">The data.</param>
        private void OnGenerationCallback(NativeApi.sd_generation_progress_t* progress, void* data)
        {
            try
            {
                if (progress == null)
                    return;

                var stage = Utf8StringMarshaller.ConvertToManaged(progress->stage);
                if (stage == StageLoading)
                {
                    ReportLoading((int)progress->completed, (int)progress->total);
                    return;
                }

                if (stage == StageTiling)
                {
                    if (_stage != null)
                        ReportProgress((int)progress->completed, (int)progress->total, 0);
                    return;
                }

                if (stage == StagePreparing && _isSampling)
                    return;

                _stage = stage;
                _detail = Utf8StringMarshaller.ConvertToManaged(progress->detail);
                _isSampling |= stage == StageSampling;
                if (_stage != StageSampling || progress->stage_data == null)
                {
                    ReportProgress((int)progress->completed, (int)progress->total, 0);
                    return;
                }

                var sampling = (NativeApi.sd_sampling_progress_t*)progress->stage_data;
                ReportProgress((int)progress->completed, (int)progress->total, sampling->step_seconds * 1000f, GetPreviewFrames(sampling));
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
        }


        /// <summary>
        /// Copies the preview frames of a sampling step, the noisy or denoised frames as requested by the options.
        /// </summary>
        /// <param name="sampling">The sampling progress, its frames are borrowed for the duration of the callback.</param>
        /// <returns>The frames, or <c>null</c> when the step has no preview or progress is not reported.</returns>
        private ImageTensor[] GetPreviewFrames(NativeApi.sd_sampling_progress_t* sampling)
        {
            var frames = _stableDiffusionOptions.IsPreviewNoisy ? sampling->noisy : sampling->denoised;
            if (frames.frame_count <= 0 || frames.frames == null || _progressCallback == null)
                return null;

            var managedFrames = new ImageTensor[frames.frame_count];
            for (int i = 0; i < frames.frame_count; i++)
            {
                managedFrames[i] = NativeApiExtensions.ToImageTensor(frames.frames[i]);
            }
            return managedFrames;
        }


        /// <summary>
        /// Called when a prompt image request is emitted.
        /// </summary>
        /// <param name="source_data">The source data.</param>
        /// <param name="data">The data.</param>
        /// <param name="image_out">The image out.</param>
        private bool OnPromptImageCallback(byte* source_data, void* data, NativeApi.sd_tensor_t** image_out)
        {
            if (source_data == null || image_out == null)
                return false;

            try
            {
                var source = Utf8StringMarshaller.ConvertToManaged(source_data);
                if (string.IsNullOrWhiteSpace(source))
                    return false;

                var imagePath = Path.GetFullPath(source);
                if (!File.Exists(imagePath))
                    return false;

                // The library borrows the image until the next callback, so it is freed then or when generation ends
                var managedImage = new ImageInput(imagePath);
                FreePromptImage();
                _promptImageTensor = managedImage.ToUnmanaged();
                image_out[0] = _promptImageTensor;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }


        /// <summary>
        /// Frees the last prompt image.
        /// </summary>
        private void FreePromptImage()
        {
            if (_promptImageTensor == null)
                return;

            NativeApi.sd_tensor_free(_promptImageTensor);
            _promptImageTensor = null;
        }


        /// <summary>
        /// Begins a stage that the native generation callback does not report.
        /// </summary>
        /// <param name="stage">The stage.</param>
        /// <param name="detail">The detail.</param>
        private void BeginStage(string stage, string detail = null)
        {
            _stage = stage;
            _detail = detail;
            ReportProgress(0, 0, 0);
        }


        /// <summary>
        /// Reports progress for the current stage, the value is kept to report the stage again after loading.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="maximum">The maximum, zero when unknown.</param>
        /// <param name="elapsed">The elapsed milliseconds.</param>
        /// <param name="tensors">The preview tensors.</param>
        private void ReportProgress(int value, int maximum, float elapsed, ImageTensor[] tensors = null)
        {
            _value = value;
            _maximum = maximum;
            Report(GetStageKey(_stage, value), _detail, value, maximum, elapsed, tensors);
        }


        /// <summary>
        /// Reports the loading of components, the stage is unchanged.
        /// A component is created without a count, its weights are read with a tensor count;
        /// once they are read the current stage is reported again, as a sampling stage without its step.
        /// </summary>
        /// <param name="value">The tensors read, zero when a component is created.</param>
        /// <param name="maximum">The tensors to read, zero when a component is created.</param>
        private void ReportLoading(int value, int maximum)
        {
            Report(SubkeyComponents, null, value, maximum, 0);
            if (maximum > 0 && value >= maximum && _stage != null)
                Report(GetStageKey(_stage, 0), _detail, _value, _maximum, 0);
        }


        /// <summary>
        /// Reports the progress, initialize and components are reported as loading.
        /// </summary>
        /// <param name="subkey">The subkey.</param>
        /// <param name="message">The message.</param>
        /// <param name="value">The value.</param>
        /// <param name="maximum">The maximum, zero when unknown.</param>
        /// <param name="elapsed">The elapsed milliseconds.</param>
        /// <param name="tensors">The preview tensors.</param>
        private void Report(string subkey, string message, int value, int maximum, float elapsed, ImageTensor[] tensors = null)
        {
            if (_progressCallback == null)
                return;

            _progressCallback.Invoke(new PipelineProgress
            {
                Key = subkey == SubkeyInitialize || subkey == SubkeyComponents ? "Load" : "Generate",
                Subkey = subkey,
                Message = string.IsNullOrEmpty(message) ? null : message,
                Value = value,
                Maximum = maximum,
                Elapsed = elapsed,
                Tensors = tensors
            });
        }


        /// <summary>
        /// Gets the progress key for the stage.
        /// </summary>
        /// <param name="stage">The stage.</param>
        /// <param name="value">The value.</param>
        private static string GetStageKey(string stage, int value)
        {
            return stage switch
            {
                StageInitialize => SubkeyInitialize,
                StageExecuting => SubkeyComponents,
                StagePreparing => "TextEncoder",
                "conditioning" => "TextEncoder",
                "vae_encode" => "Encoder",
                StageSampling => value == 0 ? "Transformer" : "Step",
                "vae_decode" => "AutoEncoder",
                "audio_decode" => "AutoEncoder",
                StageUpscaling => "Upscaling",
                _ => stage
            };
        }


        /// <summary>
        /// Resets the state.
        /// </summary>
        private void ResetState()
        {
            _stage = null;
            _detail = null;
            _value = 0;
            _maximum = 0;
            _isSampling = false;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            DisposeCallbacks();
            ResetState();
            FreePromptImage();
            _upscaleContext?.Dispose();
            _stableDiffusionHandle?.Dispose();
        }
    }
}