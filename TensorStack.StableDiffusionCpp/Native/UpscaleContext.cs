using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    internal unsafe sealed class UpscaleContext : IDisposable
    {
        private const string StageTiling = "tiling";
        private const long TensorLimit = 256L * 1024 * 1024;
        private const long ImageTensorLimit = 1024L * 1024 * 1024;
        private readonly UpscaleOptions _options;
        private readonly string _imageSource;
        private readonly DiffusionGraphSafeHandle _upscaleGraphHandle;
        private Action<int, int> _tileProgressCallback;

        /// <summary>
        /// Initializes a new instance of the <see cref="UpscaleContext"/> class.
        /// Every upscaler runs as a DGL script on one context, the models are loaded by the first run and reused by the rest.
        /// </summary>
        /// <param name="options">The options.</param>
        public UpscaleContext(UpscaleOptions options)
        {
            _options = options;
            if (IsEsrgan())
            {
                if (!File.Exists(options.ModelPath))
                    throw new FileNotFoundException("Upscale model not found", options.ModelPath);

                DefaultImageOptions = new UpscaleImageOptions { ScaleFactor = GetEsrganScaleFactor(options.ModelPath) };
                _imageSource = UpscaleScript.CreateEsrganImage(options);
                DiffusionGraphSafeHandle.Check(_imageSource);
            }
            else
            {
                if (!File.Exists(options.DiffusionModelPath))
                    throw new FileNotFoundException("Upscale diffusion model not found", options.DiffusionModelPath);
                if (!File.Exists(options.VaePath))
                    throw new FileNotFoundException("Upscale VAE not found", options.VaePath);

                if (options.UpscalerType == UpscalerType.KandinskyImageSR)
                {
                    DefaultImageOptions = new UpscaleImageOptions { ScaleFactor = UpscaleScript.GetImageScaleFactor(options) };
                    _imageSource = UpscaleScript.CreateImage(options);
                    DiffusionGraphSafeHandle.Check(_imageSource);
                }
                else
                {
                    DefaultVideoOptions = new UpscaleVideoOptions();
                    DiffusionGraphSafeHandle.Check(UpscaleScript.CreateVideo(options, DefaultVideoOptions.Seed, DefaultVideoOptions.WindowSize));
                }
            }
            _upscaleGraphHandle = new DiffusionGraphSafeHandle(options.Threads, OnProgressCallback);
        }

        /// <summary>
        /// Gets the default image upscale options.
        /// </summary>
        public UpscaleImageOptions DefaultImageOptions { get; }

        /// <summary>
        /// Gets the default video upscale options.
        /// </summary>
        public UpscaleVideoOptions DefaultVideoOptions { get; }

        /// <summary>
        /// Determines whether image upscale is supported.
        /// </summary>
        public bool IsImageUpscaleSupported()
        {
            return DefaultImageOptions != null;
        }

        /// <summary>
        /// Determines whether video upscale is supported.
        /// </summary>
        public bool IsVideoUpscaleSupported()
        {
            return DefaultVideoOptions != null;
        }


        /// <summary>
        /// Upscales managed images.
        /// </summary>
        /// <param name="inputImage">The input image.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback, completed and total tiles of an ESRGAN upscale.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public ImageTensor UpscaleImage(ImageTensor inputImage, UpscaleImageOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            // Upscaling requires an RGB image
            var unmanaged = inputImage.ToUnmanaged(3);
            try
            {
                return UpscaleImage(unmanaged, options, progressCallback, cancellationToken);
            }
            finally
            {
                NativeApi.sd_tensor_free(unmanaged);
            }
        }


        /// <summary>
        /// Upscales unmanaged images, ESRGAN or Kandinsky ImageSR.
        /// The models are loaded by the first image and reused by the rest.
        /// </summary>
        /// <param name="inputImage">The RGB input image, borrowed.</param>
        /// <param name="options">The options, the scale is fixed by the loaded model.</param>
        /// <param name="progressCallback">The progress callback, completed and total tiles of an ESRGAN upscale.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.OperationCanceledException">The upscale was cancelled</exception>
        internal ImageTensor UpscaleImage(NativeApi.sd_tensor_t* inputImage, UpscaleImageOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(DefaultImageOptions);
            if (!IsEsrgan())
                ThrowIfImageTooLarge(inputImage);

            cancellationToken.ThrowIfCancellationRequested();
            _tileProgressCallback = progressCallback;
            try
            {
                using (cancellationToken.Register(_upscaleGraphHandle.Cancel))
                {
                    var unmanagedResult = _upscaleGraphHandle.Run(_imageSource, UpscaleScript.ImageInputName, inputImage, UpscaleScript.ImageOutputName);
                    if (unmanagedResult == null)
                        throw new OperationCanceledException(cancellationToken);

                    try
                    {
                        return NativeApiExtensions.ToImageTensor(unmanagedResult);
                    }
                    finally
                    {
                        NativeApi.sd_tensor_free(unmanagedResult);
                    }
                }
            }
            finally
            {
                _tileProgressCallback = null;
            }
        }


        /// <summary>
        /// Upscales managed frames.
        /// </summary>
        /// <param name="videoFrames">The video frames.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback, completed and total frames.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public ImageTensor[] UpscaleFrames(ImageTensor[] videoFrames, UpscaleImageOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var managed = new ImageTensor[videoFrames.Length];
            for (int i = 0; i < videoFrames.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progressCallback?.Invoke(i, videoFrames.Length);
                managed[i] = UpscaleImage(videoFrames[i], options, null, cancellationToken);
            }
            progressCallback?.Invoke(videoFrames.Length, videoFrames.Length);
            return managed;
        }


        /// <summary>
        /// Upscales the frames of an unmanaged result.
        /// </summary>
        /// <param name="result">The result, borrowed.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback, completed and total frames.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal ImageTensor[] UpscaleFrames(NativeApi.sd_result_t* result, UpscaleImageOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var frameCount = checked((int)NativeApi.sd_result_get_image_count(result));
            var managed = new ImageTensor[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progressCallback?.Invoke(i, frameCount);
                managed[i] = UpscaleImage(NativeApi.sd_result_get_image(result, (nuint)i), options, null, cancellationToken);
            }
            progressCallback?.Invoke(frameCount, frameCount);
            return managed;
        }


        /// <summary>
        /// Upscales managed video.
        /// </summary>
        /// <param name="videoSequence">The video sequence.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback, completed and total windows.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public VideoSequence UpscaleVideo(VideoSequence videoSequence, UpscaleVideoOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var videoFrames = UpscaleVideo(videoSequence.Frames, options, progressCallback, cancellationToken);
            return new VideoSequence(videoFrames, videoSequence.FrameRate, videoSequence.Audio);
        }


        /// <summary>
        /// Upscales managed video frames, one window at a time so each tensor stays within the library limit.
        /// The models are loaded by the first window and reused by the rest.
        /// </summary>
        /// <param name="videoFrames">The video frames, all the same size.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback, completed and total windows.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public ImageTensor[] UpscaleVideo(ImageTensor[] videoFrames, UpscaleVideoOptions options = default, Action<int, int> progressCallback = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(DefaultVideoOptions);
            if (videoFrames.IsNullOrEmpty())
                return null;

            options = options ?? DefaultVideoOptions;
            var overlap = GetWindowOverlap();
            var windowSize = GetWindowSize(videoFrames[0], options);
            var windowStep = Math.Max(1, windowSize - overlap);
            var windowCount = Math.Max(1, (int)Math.Ceiling((videoFrames.Length - overlap) / (double)windowStep));
            var result = new List<ImageTensor>(videoFrames.Length);
            using (cancellationToken.Register(_upscaleGraphHandle.Cancel))
            {
                for (int i = 0; i < windowCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progressCallback?.Invoke(i, windowCount);

                    var start = i * windowStep;
                    var count = Math.Min(windowSize, videoFrames.Length - start);
                    var source = UpscaleScript.CreateVideo(_options, options.Seed + i, windowSize);
                    var window = UpscaleWindow(source, videoFrames.AsSpan(start, count).ToArray(), cancellationToken);
                    result.AddRange(i == 0 ? window : window.AsSpan(overlap).ToArray());
                }
            }
            progressCallback?.Invoke(windowCount, windowCount);
            return result.ToArray();
        }


        /// <summary>
        /// Throws if the Kandinsky ImageSR output would exceed the library tensor limit, the tiles are accumulated in float tensors.
        /// </summary>
        /// <param name="inputImage">The input image, borrowed.</param>
        /// <exception cref="System.InvalidOperationException">The upscaled image exceeds the library tensor limit</exception>
        private void ThrowIfImageTooLarge(NativeApi.sd_tensor_t* inputImage)
        {
            var factor = DefaultImageOptions.ScaleFactor;
            var tileSize = 1024 / factor;
            var width = NativeApi.sd_tensor_dim(inputImage, 1);
            var height = NativeApi.sd_tensor_dim(inputImage, 2);
            var outputSize = Math.Max(width, tileSize) * factor * Math.Max(height, tileSize) * factor * 3 * sizeof(float);
            if (outputSize > ImageTensorLimit)
                throw new InvalidOperationException($"Image {width}x{height} is too large to upscale {factor}x, the upscaled image must fit in {ImageTensorLimit / (3 * sizeof(float)) / 1000000} megapixels.");
        }


        /// <summary>
        /// Called when the DGL context emits progress, only the tiles of an image upscale are reported.
        /// </summary>
        /// <param name="progress">The progress data, borrowed for the duration of the callback.</param>
        /// <param name="data">The data.</param>
        private void OnProgressCallback(NativeApi.sd_generation_progress_t* progress, void* data)
        {
            try
            {
                var tileProgressCallback = _tileProgressCallback;
                if (progress == null || tileProgressCallback == null)
                    return;
                if (Utf8StringMarshaller.ConvertToManaged(progress->stage) != StageTiling)
                    return;

                tileProgressCallback.Invoke((int)progress->completed, (int)progress->total);
            }
            catch (Exception)
            {
                // Exceptions must never cross the native boundary
            }
        }


        /// <summary>
        /// Determines whether the upscaler is an ESRGAN model, the diffusion upscalers have no model path.
        /// </summary>
        private bool IsEsrgan()
        {
            return !string.IsNullOrEmpty(_options.ModelPath);
        }


        /// <summary>
        /// Gets the scale of an ESRGAN model, read from its metadata.
        /// </summary>
        /// <param name="modelPath">The model path.</param>
        /// <exception cref="System.Exception">Failed to load upscale model</exception>
        private static int GetEsrganScaleFactor(string modelPath)
        {
            var scale = NativeApi.sd_upscaler_probe_scale(modelPath);
            if (scale <= 0)
                throw new Exception($"Failed to load upscale model: {NativeApi.GetLastError()}");

            return scale;
        }


        /// <summary>
        /// Upscales one window of frames.
        /// </summary>
        /// <param name="source">The script source.</param>
        /// <param name="windowFrames">The window frames.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.OperationCanceledException">The upscale was cancelled</exception>
        private ImageTensor[] UpscaleWindow(string source, ImageTensor[] windowFrames, CancellationToken cancellationToken)
        {
            var unmanagedFrames = windowFrames.ToUnmanaged(3);
            try
            {
                var unmanagedResult = _upscaleGraphHandle.Run(source, UpscaleScript.VideoInputName, unmanagedFrames, UpscaleScript.VideoOutputName);
                if (unmanagedResult == null)
                    throw new OperationCanceledException(cancellationToken);

                try
                {
                    return NativeApiExtensions.ToImageTensors(unmanagedResult);
                }
                finally
                {
                    NativeApi.sd_tensor_free(unmanagedResult);
                }
            }
            finally
            {
                NativeApi.sd_tensor_free(unmanagedFrames);
            }
        }


        /// <summary>
        /// Gets the frames shared by consecutive windows, RelayVSR repeats one frame and drops the duplicate when joining.
        /// </summary>
        private int GetWindowOverlap()
        {
            return _options.UpscalerType == UpscalerType.RelayVSR ? 1 : 0;
        }


        /// <summary>
        /// Gets the frames per window.
        /// SeedVR2 pads each window to 4n+1 frames and its float tensors must fit the library limit, so the chunk is reduced for large outputs.
        /// </summary>
        /// <param name="frame">A video frame.</param>
        /// <param name="options">The options.</param>
        private int GetWindowSize(ImageTensor frame, UpscaleVideoOptions options)
        {
            if (_options.UpscalerType == UpscalerType.RelayVSR)
                return Math.Max(2, options.WindowSize);

            var factor = Math.Max(1, _options.ScaleFactor);
            var alignedWidth = (long)Math.Ceiling(frame.Dimensions[3] * factor / 16.0) * 16;
            var alignedHeight = (long)Math.Ceiling(frame.Dimensions[2] * factor / 16.0) * 16;
            var frameLimit = TensorLimit / (alignedWidth * alignedHeight * 3 * sizeof(float));
            var chunkLimit = Math.Max(0, (frameLimit - 1) / 4) * 4 + 1;
            return (int)Math.Clamp(options.TemporalChunkSize, 1, chunkLimit);
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _upscaleGraphHandle?.Dispose();
        }
    }
}
