using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Image;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.VisionCpp.Common;
using TensorStack.VisionCpp.Native;

namespace TensorStack.VisionCpp.Pipelines
{
    /// <summary>
    /// Image to map extractor pipeline (edges, line art, depth). This class cannot be inherited.
    /// </summary>
    public sealed class ExtractorPipeline
        : IPipeline<ImageTensor, ExtractorImageOptions>,
          IPipeline<VideoSequence, ExtractorVideoOptions>,
          IPipelineStream<VideoFrame, ExtractorStreamOptions>
    {
        private readonly ExtractorConfig _config;
        private MapModel _model;

        /// <summary>
        /// Initializes a new instance of the <see cref="ExtractorPipeline"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public ExtractorPipeline(ExtractorConfig config)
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
        public async Task<ImageTensor> RunAsync(ExtractorImageOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            var resultTensor = await ExtractInternalAsync(options.Image, options, progressCallback, cancellationToken);
            progressCallback?.Report(new RunProgress(timestamp));
            return resultTensor;
        }


        /// <summary>
        /// Run the pipeline on a video.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A Task&lt;VideoSequence&gt; representing the asynchronous operation.</returns>
        public async Task<VideoSequence> RunAsync(ExtractorVideoOptions options, IProgress<RunProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            var videoLength = options.Video.FrameCount;
            var results = new ImageTensor[videoLength];
            await LoadAsync(cancellationToken);
            for (int i = 0; i < videoLength; i++)
            {
                var frameTime = Stopwatch.GetTimestamp();
                results[i] = await ExtractInternalAsync(options.Video.Frames[i], options, default, cancellationToken);
                progressCallback?.Report(new RunProgress(i + 1, videoLength, frameTime));
            }

            var resultVideoSequence = new VideoSequence(results, options.Video.FrameRate);
            progressCallback?.Report(new RunProgress(timestamp));
            return resultVideoSequence;
        }


        /// <summary>
        /// Run the pipeline on a video stream.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>IAsyncEnumerable&lt;VideoFrame&gt;.</returns>
        public async IAsyncEnumerable<VideoFrame> RunAsync(ExtractorStreamOptions options, IProgress<RunProgress> progressCallback = default, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var frameCount = 0;
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            await foreach (var videoFrame in options.Stream)
            {
                var frameTime = Stopwatch.GetTimestamp();
                var resultTensor = await ExtractInternalAsync(videoFrame.Frame, options, default, cancellationToken);
                progressCallback?.Report(new RunProgress(++frameCount, 0, frameTime));
                yield return new VideoFrame(videoFrame.Index, resultTensor, videoFrame.SourceFrameRate);
            }
            progressCallback?.Report(new RunProgress(timestamp));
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
        /// Run the extractor on an image.
        /// </summary>
        /// <param name="imageTensor">The image tensor.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<ImageTensor> ExtractInternalAsync(ImageTensor imageTensor, ExtractorOptions options, IProgress<RunProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isTiled = options.IsTileEnabled
                && _config.Runtime == VisionCppRuntime.Ncnn
                && (imageTensor.Width > options.MaxTileSize || imageTensor.Height > options.MaxTileSize);
            var resultTensor = isTiled
                ? await Task.Run(() => ExecuteTileExtractor(imageTensor, options, progressCallback, cancellationToken), cancellationToken)
                : await Task.Run(() => ExecuteExtractor(imageTensor, options, true), cancellationToken);

            if (options.MergeInput)
                resultTensor = MergeResult(imageTensor, resultTensor);

            return resultTensor;
        }


        /// <summary>
        /// Execute extractor inference.
        /// </summary>
        /// <param name="imageInput">The image input.</param>
        /// <param name="options">The options.</param>
        /// <param name="useSampleSize">if set to <c>true</c> resize the input to the model sample size.</param>
        private ImageTensor ExecuteExtractor(ImageTensor imageInput, ExtractorOptions options, bool useSampleSize)
        {
            var outputTensor = _model.Run(imageInput, useSampleSize);
            var outputSpan = outputTensor.Memory.Span;
            if (_config.OutputNormalization == Normalization.MinMaxOneToOne || _config.OutputNormalization == Normalization.MinMaxZeroToOne)
                outputSpan.Normalize(Normalization.MinMaxZeroToOne);

            TensorHelper.ToImageRange(outputSpan, options.IsInverted);
            var outputImage = outputTensor.AsImageTensor();
            if (outputImage.Width != imageInput.Width || outputImage.Height != imageInput.Height)
                outputImage = outputImage.ResizeImage(imageInput.Width, imageInput.Height, ResizeMode.Stretch);

            return outputImage;
        }


        /// <summary>
        /// Execute tiled extractor inference.
        /// </summary>
        /// <param name="inputImage">The input image.</param>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private ImageTensor ExecuteTileExtractor(ImageTensor inputImage, ExtractorOptions options, IProgress<RunProgress> progressCallback, CancellationToken cancellationToken)
        {
            var tileSize = options.MaxTileSize - options.TileOverlap;
            var outputImage = new ImageTensor(inputImage.Height, inputImage.Width);
            var weightSum = ImageTiles.CreateWeightSum(outputImage);
            var imageTiles = ImageTiles.ComputeTiles(inputImage, tileSize, options.MaxTileSize);
            var weightMap = ImageTiles.CreateWeightMap(options.MaxTileSize, options.TileOverlap);
            for (int i = 0; i < imageTiles.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var imageTile = imageTiles[i];
                var tileSpan = ImageTiles.ExtractTileSpan(inputImage, imageTile.X, imageTile.Y, imageTile.TileSize, 3);
                var tileTensor = new Tensor<float>(tileSpan.Span.ToArray(), tileSpan.Dimensions);
                var resultTile = ExecuteExtractor(tileTensor.AsImageTensor(), options, false);
                ImageTiles.BlendTile(outputImage, weightSum, resultTile, weightMap, imageTile.X, imageTile.Y, 1);
                progressCallback?.Report(new RunProgress(i + 1, imageTiles.Count));
            }
            return ImageTiles.Normalize(outputImage, weightSum);
        }


        /// <summary>
        /// Merges the result into the alpha channel of the input.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="output">The output.</param>
        /// <returns>ImageTensor.</returns>
        private static ImageTensor MergeResult(ImageTensor input, ImageTensor output)
        {
            var mergedInput = input.CloneAs();
            mergedInput.UpdateAlphaChannel(output);
            return mergedInput;
        }


        /// <summary>
        /// Creates an ExtractorPipeline
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>ExtractorPipeline.</returns>
        public static ExtractorPipeline Create(ExtractorConfig configuration)
        {
            return new ExtractorPipeline(configuration);
        }
    }
}
