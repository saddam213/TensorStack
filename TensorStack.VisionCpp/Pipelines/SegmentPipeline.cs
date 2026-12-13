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
    /// Segment Anything object mask pipeline. This class cannot be inherited.
    /// </summary>
    public sealed class SegmentPipeline : IPipeline<ImageTensor, SegmentImageOptions>
    {
        private readonly ExtractorConfig _config;
        private VisionCppContext _model;

        /// <summary>
        /// Initializes a new instance of the <see cref="SegmentPipeline"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public SegmentPipeline(ExtractorConfig config)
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

            return Task.Run(() => _model = new VisionCppContext(_config.Path, VisionCppModelFamily.SegmentAnything, _config.DeviceIndex), cancellationToken);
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
        /// <returns>A white on black mask of the selected object.</returns>
        public async Task<ImageTensor> RunAsync(SegmentImageOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var resultTensor = await Task.Run(() => Segment(options), cancellationToken);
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
        /// Creates the object mask for the prompt.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>ImageTensor.</returns>
        private ImageTensor Segment(SegmentImageOptions options)
        {
            var inputImage = options.Image;
            var maskTensor = _model.Run(inputImage, GetPrompt(options));
            if (maskTensor.Dimensions[3] != inputImage.Width || maskTensor.Dimensions[2] != inputImage.Height)
                maskTensor = maskTensor.ResizeTensor(inputImage.Width, inputImage.Height, ResizeMode.Stretch, ResizeMethod.Bilinear);

            var maskSpan = maskTensor.Memory.Span;
            var pixelCount = inputImage.Width * inputImage.Height;
            var outputImage = new ImageTensor(inputImage.Height, inputImage.Width, 1);
            var outputSpan = outputImage.Memory.Span;
            for (int i = 0; i < pixelCount; i++)
            {
                var value = Math.Clamp(maskSpan[i], 0f, 1f) * 2f - 1f;
                outputSpan[i] = value;
                outputSpan[pixelCount + i] = value;
                outputSpan[2 * pixelCount + i] = value;
            }
            return outputImage;
        }


        /// <summary>
        /// Gets the native prompt arguments, a point or a box.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>System.Int32[].</returns>
        private static int[] GetPrompt(SegmentImageOptions options)
        {
            var maxX = options.Image.Width - 1;
            var maxY = options.Image.Height - 1;
            var x = Math.Clamp(options.PosX, 0, maxX);
            var y = Math.Clamp(options.PosY, 0, maxY);
            if (options.Width > 0 && options.Height > 0)
                return [x, y, Math.Clamp(options.PosX + options.Width, 0, maxX), Math.Clamp(options.PosY + options.Height, 0, maxY)];

            return [x, y];
        }


        /// <summary>
        /// Creates a SegmentPipeline
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>SegmentPipeline.</returns>
        public static SegmentPipeline Create(ExtractorConfig configuration)
        {
            return new SegmentPipeline(configuration);
        }
    }
}
