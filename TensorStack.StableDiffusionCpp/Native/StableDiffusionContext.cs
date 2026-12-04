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
        private const string StageLoading = "loading";
        private const string StageSampling = "sampling";
        private const string StageUpscaling = "upscaling";
        private const string DetailImage = "image";
        private const string DetailVideo = "video";
        private const string DetailFrames = "frames";
        private readonly NativeApi.sd_log_cb_t _unmanagedLogCallback;
        private readonly NativeApi.sd_preview_cb_t _unmanagedPreviewCallback;
        private readonly NativeApi.sd_progress_cb_t _unmanagedProgressCallback;
        private readonly NativeApi.sd_generation_progress_cb_t _unmanagedGenerationCallback;
        private readonly NativeApi.sd_prompt_image_cb_t _unmanagedPromptImageCallback;
        private readonly Action<LogLevelType, string> _logCallback;
        private readonly Action<PipelineProgress> _progressCallback;
        private readonly StableDiffusionSafeHandle _stableDiffusionHandle;
        private readonly UpscaleContext _upscaleContext;
        private readonly StableDiffusionOptions _stableDiffusionOptions;
        private readonly UpscaleOptions _upscaleOptions;
        private ImageTensor[] _previewTensors;
        private NativeApi.sd_tensor_t* _promptImageTensor;
        private string _stage;
        private string _detail;
        private float _elapsed;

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
            _unmanagedPreviewCallback = OnPreviewCallback;
            _unmanagedProgressCallback = OnProgressCallback;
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
                BeginStage(StageLoading);
                _stableDiffusionHandle = new StableDiffusionSafeHandle(_stableDiffusionOptions);
                NativeApi.sd_set_generation_progress_callback(_stableDiffusionHandle.GetContext(), _unmanagedGenerationCallback, null);
                if (_stableDiffusionOptions.PreviewType != PreviewType.Disabled && _stableDiffusionOptions.PreviewType != PreviewType.Default)
                {
                    var status = NativeApi.sd_set_preview_callback(_unmanagedPreviewCallback, _stableDiffusionOptions.PreviewType.ToUnmanaged(), _stableDiffusionOptions.PreviewInterval, !_stableDiffusionOptions.IsPreviewNoisy, _stableDiffusionOptions.IsPreviewNoisy, null);
                    NativeApi.ThrowIfFailed(status, "Failed to set preview callback");
                }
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
                BeginStage(StageLoading);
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
                BeginStage(StageLoading);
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
                            return _upscaleContext.UpscaleImage(unmanagedImage, options.UpscaleOptions, cancellationToken);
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
                            managedVideo = _upscaleContext.UpscaleFrames(unmanagedResult, _upscaleContext.DefaultImageOptions, cancellationToken);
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
                return _upscaleContext.UpscaleImage(image, options, cancellationToken);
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
                return _upscaleContext.UpscaleFrames(videoFrames, options, cancellationToken);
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
            NativeApi.sd_set_log_callback(_unmanagedLogCallback, null);
            NativeApi.sd_set_progress_callback(_unmanagedProgressCallback, null);
        }


        /// <summary>
        /// Disposes the callbacks.
        /// </summary>
        private void DisposeCallbacks()
        {
            NativeApi.sd_set_log_callback(null, null);
            NativeApi.sd_set_progress_callback(null, null);
            if (_unmanagedGenerationCallback != null && _stableDiffusionHandle != null)
                NativeApi.sd_set_generation_progress_callback(_stableDiffusionHandle.GetContext(), null, null);
            if (_unmanagedPreviewCallback != null)
                NativeApi.sd_set_preview_callback(null, PreviewType.Disabled.ToUnmanaged(), 1, false, false, null);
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
        /// Called when unmanaged preview is emitted, the frames are held until the sampling step is reported.
        /// </summary>
        /// <param name="step">The step.</param>
        /// <param name="frame_count">The frame count.</param>
        /// <param name="frames">The frames, borrowed for the duration of the callback.</param>
        /// <param name="is_noisy">if set to <c>true</c> [is noisy].</param>
        /// <param name="data">The data.</param>
        private void OnPreviewCallback(int step, int frame_count, NativeApi.sd_tensor_t** frames, bool is_noisy, void* data)
        {
            try
            {
                if (frames == null || frame_count == 0 || _progressCallback == null)
                    return;

                var managedFrames = new ImageTensor[frame_count];
                for (int i = 0; i < frame_count; i++)
                {
                    managedFrames[i] = NativeApiExtensions.ToImageTensor(frames[i]);
                }
                _previewTensors = managedFrames;
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
        }


        /// <summary>
        /// Called when unmanaged progress is emitted, reported against the current stage.
        /// While sampling only the elapsed time is kept, the step is reported by the generation callback that follows.
        /// </summary>
        /// <param name="step">The step.</param>
        /// <param name="steps">The steps.</param>
        /// <param name="time">The time.</param>
        /// <param name="data">The data.</param>
        private void OnProgressCallback(int step, int steps, float time, void* data)
        {
            try
            {
                _elapsed = GetElapsed(time);
                if (_stage == null || _stage == StageSampling || _detail == DetailVideo)
                    return;

                ReportProgress(step, steps, _elapsed);
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
        }


        /// <summary>
        /// Called when a video upscale window completes, the native progress of each window is not reported.
        /// </summary>
        /// <param name="completed">The completed windows.</param>
        /// <param name="total">The total windows.</param>
        private void OnUpscaleProgress(int completed, int total)
        {
            ReportProgress(completed, total, 0);
        }


        /// <summary>
        /// Called when generation progress is emitted, sets the current stage and reports it.
        /// </summary>
        /// <param name="progress">The generation progress data.</param>
        /// <param name="data">The data.</param>
        private void OnGenerationCallback(NativeApi.sd_generation_progress_t* progress, void* data)
        {
            try
            {
                if (progress == null)
                    return;

                _stage = Utf8StringMarshaller.ConvertToManaged(progress->stage);
                _detail = Utf8StringMarshaller.ConvertToManaged(progress->detail);
                if (_stage != StageSampling)
                {
                    _elapsed = 0;
                    ReportProgress((int)progress->completed, (int)progress->total, 0);
                    return;
                }

                if (progress->completed == 0)
                {
                    _elapsed = 0;
                    _previewTensors = null;
                }

                ReportProgress((int)progress->completed, (int)progress->total, _elapsed, _previewTensors);
                _previewTensors = null;
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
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
            _elapsed = 0;
            ReportProgress(0, 0, 0);
        }


        /// <summary>
        /// Reports progress for the current stage.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="maximum">The maximum, zero when unknown.</param>
        /// <param name="elapsed">The elapsed milliseconds.</param>
        /// <param name="tensors">The preview tensors.</param>
        private void ReportProgress(int value, int maximum, float elapsed, ImageTensor[] tensors = null)
        {
            if (_progressCallback == null)
                return;

            _progressCallback.Invoke(new PipelineProgress
            {
                Key = _stage == StageLoading ? "Load" : "Generate",
                Subkey = GetStageKey(_stage, value),
                Message = string.IsNullOrEmpty(_detail) ? null : _detail,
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
                StageLoading => "Initialize",
                "preparing" => "Initialize",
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
        /// Gets the elapsed milliseconds from the native progress time.
        /// </summary>
        /// <param name="time">The time in seconds.</param>
        private static float GetElapsed(float time)
        {
            if ((int)time == 2000)
                return 0;

            return time * 1000f;
        }


        /// <summary>
        /// Resets the state.
        /// </summary>
        private void ResetState()
        {
            _stage = null;
            _detail = null;
            _elapsed = 0;
            _previewTensors = null;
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