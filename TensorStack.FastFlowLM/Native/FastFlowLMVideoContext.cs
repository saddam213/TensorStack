using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using TensorStack.Common.Tensor;
using TensorStack.FastFlowLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// A video model loaded through the StrixFlow library (LTX-2.5, MiniMax-H3-Video): the prompt is read on the CPU, the denoising
    /// steps run on the NPU and the latents are decoded to frames (on the CPU; MiniMax-H3-Video runs its decoder blocks on the NPU).
    /// </summary>
    internal sealed unsafe class FastFlowLMVideoContext : FastFlowLMDiffusionContext
    {
        private const float DefaultSeconds = 5;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMVideoContext"/> class.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="kernelsDirectory">The folder of the kernel set of the model, null for the set built into StrixFlow.dll (open_kernels in the model folder first when STRIXFLOW_LOCAL_KERNELS is set).</param>
        /// <param name="componentPaths">The folders a weight file or tokenizer the model folder does not hold is looked for in, in order; null for none.</param>
        /// <param name="isLowMemory">Load each part of the model when a run needs it and unload it after, instead of keeping everything loaded.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMVideoContext(string modelDirectory, string kernelsDirectory = null, IReadOnlyList<string> componentPaths = null, bool isLowMemory = false, ILogger logger = null)
            : base(modelDirectory, kernelsDirectory, componentPaths, "video", isLowMemory, logger) { }

        public int FirstFrames { get; private set; }
        public int FrameStep { get; private set; }
        public int MaxTokens { get; private set; }
        public float FrameRate { get; private set; }


        /// <summary>
        /// Gets the frame count of a video. When none is asked for, the shortest of the model's frame counts that lasts
        /// <see cref="DefaultSeconds"/> at its frame rate (LTX-2.5 121, MiniMax-H3 124).
        /// </summary>
        /// <param name="frames">The frame count asked for, 0 for about five seconds.</param>
        public int GetFrameCount(int frames)
        {
            if (frames > 0)
                return frames;

            var remaining = DefaultSeconds * FrameRate - FirstFrames;
            return FirstFrames + FrameStep * (int)MathF.Ceiling(MathF.Max(0, remaining) / FrameStep);
        }


        /// <summary>
        /// Generates a video.
        /// </summary>
        /// <param name="options">The options: width and height multiples of <see cref="FastFlowLMDiffusionContext.SizeStep"/>, the frame count
        /// <see cref="FirstFrames"/> plus a multiple of <see cref="FrameStep"/> (0: about five seconds), the frame rate 0 for the model's.</param>
        /// <param name="stageCallback">The callback that receives each stage as it starts: text, step or decode, the step and the step count.</param>
        /// <param name="cancellationToken">The cancellation token, a video stops between its stages.</param>
        public VideoSequence Generate(GenerateVideoOptions options, Action<string, int, int> stageCallback, CancellationToken cancellationToken)
        {
            // Validate
            var width = options.Width;
            var height = options.Height;
            var frames = GetFrameCount(options.Frames);
            if (frames < FirstFrames || (frames - FirstFrames) % FrameStep != 0)
                throw new ArgumentException($"The model makes {FirstFrames} + {FrameStep} k frames, {frames} is not supported.", nameof(options));
            if (width % SizeStep != 0 || height % SizeStep != 0)
                throw new ArgumentException($"The width and height are multiples of {SizeStep}, {width} x {height} is not supported.", nameof(options));
            ThrowIfStepsNotSupported(options.Steps, nameof(options));
            ThrowIfSamplingNotSupported(options.GuidanceScale, options.Sampler, options.Scheduler, nameof(options));

            // LoRA
            SetLoras(options.Loras, nameof(options));

            // Generate
            var pixels = default(byte[]);
            var count = 0;
            fixed (byte* promptPointer = Utf8(options.Prompt ?? string.Empty))
            fixed (byte* negativePointer = GetNegativePrompt(options.NegativePrompt, options.GuidanceScale))
            {
                var request = new NativeApi.VideoRequest
                {
                    Prompt = promptPointer,
                    Width = width,
                    Height = height,
                    Frames = frames,
                    FrameRate = options.FrameRate,
                    Steps = options.Steps,
                    Seed = (ulong)Math.Max(0, options.Seed),
                    Sampling = CreateSampling(negativePointer, options.GuidanceScale, options.Sampler, options.Scheduler)
                };
                pixels = Generate<byte>(static (model, data, onProgress, user, buffer, ref size) => NativeApi.sf_video_generate(model, (NativeApi.VideoRequest*)data, onProgress, user, (byte*)buffer, ref size), &request, "generate the video", stageCallback, cancellationToken, out count);
            }

            // Frames
            var frameBytes = (long)width * height * 3;
            var frameCount = (int)(count / frameBytes);
            var images = new ImageTensor[frameCount];
            for (int i = 0; i < frameCount; i++)
                images[i] = ReadPixels(pixels, i * frameBytes, width, height);

            // Result
            return new VideoSequence(images, options.FrameRate > 0 ? options.FrameRate : FrameRate);
        }


        /// <summary>
        /// Reads the frame rule, the frame rate and the size limits of the model.
        /// </summary>
        protected override void ReadInfo()
        {
            NativeApi.ThrowOnError(NativeApi.sf_video_info(Handle, out var firstFrames, out var frameStep, out var maxTokens, out var frameRate), "read the video format");
            FirstFrames = firstFrames;
            FrameStep = frameStep;
            MaxTokens = maxTokens;
            FrameRate = frameRate;
            ReadSizeLimits();

            // The frame rule and the size step divide requests: a model folder that gives none of them is refused here
            if (FirstFrames <= 0 || FrameStep <= 0 || SizeStep <= 0)
                throw new InvalidOperationException($"The video model gives no frame rule or size step (first frames {FirstFrames}, frame step {FrameStep}, size step {SizeStep}).");
        }
    }
}
