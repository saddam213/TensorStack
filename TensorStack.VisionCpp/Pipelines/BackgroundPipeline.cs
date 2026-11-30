using System;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.VisionCpp.Common;
using TensorStack.VisionCpp.Native;

namespace TensorStack.VisionCpp.Pipelines
{
    /// <summary>
    /// Background mask and removal pipeline. This class cannot be inherited.
    /// </summary>
    public sealed class BackgroundPipeline : IPipeline<ImageTensor, BackgroundImageOptions>
    {
        private readonly ExtractorConfig _config;
        private MapModel _model;

        /// <summary>
        /// Initializes a new instance of the <see cref="BackgroundPipeline"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public BackgroundPipeline(ExtractorConfig config)
        {
            _config = config;
        }


        /// <summary>
        /// Loads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task LoadAsync(CancellationToken cancellationToken = default)
        {
            if (_model != null)
                return Task.CompletedTask;

            return Task.Run(() => _model = new MapModel(_config), cancellationToken);
        }


        /// <summary>
        /// Unloads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            Dispose();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Run the pipeline on an image.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A Task&lt;ImageTensor&gt; representing the asynchronous operation.</returns>
        public async Task<ImageTensor> RunAsync(BackgroundImageOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var resultTensor = await Task.Run(() => ExtractBackground(options), cancellationToken);
            progressCallback?.Report(new RunProgress(timestamp));
            return resultTensor;
        }


        /// <summary>
        /// Disposes this pipeline.
        /// </summary>
        public void Dispose()
        {
            _model?.Dispose();
            _model = null;
        }


        /// <summary>
        /// Run background extraction on the input image.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>ImageTensor.</returns>
        private ImageTensor ExtractBackground(BackgroundImageOptions options)
        {
            var inputImage = options.Image;
            var maskTensor = _model.Run(inputImage);
            if (maskTensor.Dimensions[3] != inputImage.Width || maskTensor.Dimensions[2] != inputImage.Height)
                maskTensor = maskTensor.ResizeTensor(inputImage.Width, inputImage.Height, ResizeMode.Stretch, ResizeMethod.Bilinear);

            var isMask = options.Mode == BackgroundMode.MaskForeground || options.Mode == BackgroundMode.MaskBackground;
            var isInverted = options.Mode == BackgroundMode.MaskBackground || options.Mode == BackgroundMode.RemoveForeground;
            var outputImage = isMask
                ? new ImageTensor(inputImage.Height, inputImage.Width, options.MaskFill)
                : inputImage.CloneAs();

            var maskSpan = maskTensor.Memory.Span;
            if (options.IsTransparentSupported)
            {
                TensorHelper.ToImageRange(maskSpan, isInverted);
                outputImage.UpdateAlphaChannel(maskSpan);
            }
            else
            {
                for (int i = 0; i < maskSpan.Length; i++)
                {
                    var value = Math.Clamp(maskSpan[i], 0f, 1f);
                    maskSpan[i] = isInverted ? 1f - value : value;
                }
                outputImage.FlattenAlphaChannel(maskSpan);
            }
            return outputImage;
        }


        /// <summary>
        /// Creates an BackgroundPipeline
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>BackgroundPipeline.</returns>
        public static BackgroundPipeline Create(ExtractorConfig configuration)
        {
            return new BackgroundPipeline(configuration);
        }
    }
}
