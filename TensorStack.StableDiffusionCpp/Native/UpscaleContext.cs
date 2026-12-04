using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    internal unsafe sealed class UpscaleContext : IDisposable
    {
        private const long TensorLimit = 256L * 1024 * 1024;
        private const long ImageTensorLimit = 1024L * 1024 * 1024;
        private readonly UpscaleOptions _options;
        private readonly UpscaleImageSafeHandle _upscaleImageHandle;
        private readonly DiffusionGraphSafeHandle _upscaleGraphHandle;

        /// <summary>
        /// Initializes a new instance of the <see cref="UpscaleContext"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        public UpscaleContext(UpscaleOptions options)
        {
            _options = options;
            if (!string.IsNullOrEmpty(options.ModelPath))
            {
                _upscaleImageHandle = new UpscaleImageSafeHandle(options);
                DefaultImageOptions = _upscaleImageHandle.DefaultOptions;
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
                    DiffusionGraphSafeHandle.Check(UpscaleScript.CreateImage(options));
                }
                else
                {
                    DefaultVideoOptions = new UpscaleVideoOptions();
                    DiffusionGraphSafeHandle.Check(UpscaleScript.CreateVideo(options, DefaultVideoOptions.Seed, DefaultVideoOptions.WindowSize));
                }
                _upscaleGraphHandle = new DiffusionGraphSafeHandle(options.Threads);
            }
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
        /// <param name="cancellationToken">The cancellation token.</param>
        public ImageTensor UpscaleImage(ImageTensor inputImage, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            // Upscaling requires an RGB image
            var unmanaged = inputImage.ToUnmanaged(3);
            try
            {
                return UpscaleImage(unmanaged, options, cancellationToken);
            }
            finally
            {
                NativeApi.sd_tensor_free(unmanaged);
            }
        }


        /// <summary>
        /// Upscales unmanaged images.
        /// </summary>
        /// <param name="inputImage">The input image, borrowed.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal ImageTensor UpscaleImage(NativeApi.sd_tensor_t* inputImage, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            if (_upscaleImageHandle == null)
                return UpscaleImageGraph(inputImage, cancellationToken);

            return UpscaleImageInternal(inputImage, options);
        }


        /// <summary>
        /// Upscales managed frames.
        /// </summary>
        /// <param name="videoFrames">The video frames.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public ImageTensor[] UpscaleFrames(ImageTensor[] videoFrames, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            var managed = new ImageTensor[videoFrames.Length];
            for (int i = 0; i < videoFrames.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                managed[i] = UpscaleImage(videoFrames[i], options, cancellationToken);
            }
            return managed;
        }


        /// <summary>
        /// Upscales the frames of an unmanaged result.
        /// </summary>
        /// <param name="result">The result, borrowed.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal ImageTensor[] UpscaleFrames(NativeApi.sd_result_t* result, UpscaleImageOptions options = default, CancellationToken cancellationToken = default)
        {
            var frameCount = checked((int)NativeApi.sd_result_get_image_count(result));
            var managed = new ImageTensor[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                managed[i] = UpscaleImage(NativeApi.sd_result_get_image(result, (nuint)i), options, cancellationToken);
            }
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
        /// Upscales unmanaged image.
        /// </summary>
        /// <param name="inputImage">The input image, borrowed.</param>
        /// <param name="options">The options, the scale is fixed by the loaded model.</param>
        private ImageTensor UpscaleImageInternal(NativeApi.sd_tensor_t* inputImage, UpscaleImageOptions options)
        {
            using (var parameters = NativeApiExtensions.ToUnmanagedUpscale(inputImage))
            {
                var status = NativeApi.sd_upscale(_upscaleImageHandle.GetContext(), parameters.Handle, out NativeApi.sd_result_t* unmanagedResult);
                NativeApi.ThrowIfFailed(status, "Failed to upscale image");

                try
                {
                    if (NativeApi.sd_result_get_image_count(unmanagedResult) == 0)
                        return null;

                    return NativeApiExtensions.ToImageTensor(NativeApi.sd_result_get_image(unmanagedResult, 0));
                }
                finally
                {
                    NativeApi.sd_result_free(unmanagedResult);
                }
            }
        }


        /// <summary>
        /// Upscales unmanaged image with the diffusion upscaler, Kandinsky ImageSR.
        /// The models are loaded by the first image and reused by the rest.
        /// </summary>
        /// <param name="inputImage">The input image, borrowed.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.InvalidOperationException">The upscaled image exceeds the library tensor limit</exception>
        /// <exception cref="System.OperationCanceledException">The upscale was cancelled</exception>
        private ImageTensor UpscaleImageGraph(NativeApi.sd_tensor_t* inputImage, CancellationToken cancellationToken)
        {
            var factor = DefaultImageOptions.ScaleFactor;
            var tileSize = 1024 / factor;
            var width = NativeApi.sd_tensor_dim(inputImage, 1);
            var height = NativeApi.sd_tensor_dim(inputImage, 2);
            var outputSize = Math.Max(width, tileSize) * factor * Math.Max(height, tileSize) * factor * 3 * sizeof(float);
            if (outputSize > ImageTensorLimit)
                throw new InvalidOperationException($"Image {width}x{height} is too large to upscale {factor}x, the upscaled image must fit in {ImageTensorLimit / (3 * sizeof(float)) / 1000000} megapixels.");

            cancellationToken.ThrowIfCancellationRequested();
            using (cancellationToken.Register(_upscaleGraphHandle.Cancel))
            {
                var unmanagedResult = _upscaleGraphHandle.Run(UpscaleScript.CreateImage(_options), UpscaleScript.ImageInputName, inputImage, UpscaleScript.ImageOutputName);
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
            _upscaleImageHandle?.Dispose();
            _upscaleGraphHandle?.Dispose();
        }
    }
}
