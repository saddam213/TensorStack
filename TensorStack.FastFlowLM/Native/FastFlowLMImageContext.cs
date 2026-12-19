using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.FastFlowLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// An image model loaded through the StrixFlow library: the denoising steps run on the NPU, the text encoder and VAE on the NPU or the CPU depending on the model.
    /// </summary>
    internal sealed unsafe class FastFlowLMImageContext : FastFlowLMDiffusionContext
    {
        private const int MaxSizes = 32;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMImageContext"/> class.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="kernelsDirectory">The folder of the kernel set of the model, null for the set built into StrixFlow.dll (open_kernels in the model folder first when STRIXFLOW_LOCAL_KERNELS is set).</param>
        /// <param name="componentPaths">The folders a weight file or tokenizer the model folder does not hold is looked for in, in order; null for none.</param>
        /// <param name="isLowMemory">Load each part of the model when a run needs it and unload it after, instead of keeping everything loaded.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMImageContext(string modelDirectory, string kernelsDirectory = null, IReadOnlyList<string> componentPaths = null, bool isLowMemory = false, ILogger logger = null)
            : base(modelDirectory, kernelsDirectory, componentPaths, "image", isLowMemory, logger) { }

        public IReadOnlyList<int> Sizes { get; private set; }
        public IReadOnlyList<int> EditSizes { get; private set; }
        public int MaxPromptTokens { get; private set; }


        /// <summary>
        /// Counts the tokens of a prompt as the model reads it, with the template of the model around the text.
        /// An image reads the first <see cref="MaxPromptTokens"/> of them.
        /// </summary>
        /// <param name="prompt">The prompt.</param>
        public int CountTokens(string prompt)
        {
            var count = 0;
            var result = NativeApi.sf_image_tokenize(Handle, prompt ?? string.Empty, null, ref count);
            if (result != NativeApi.ErrorBuffer)
                NativeApi.ThrowOnError(result, "tokenize the prompt");

            return count;
        }


        /// <summary>
        /// Throws if the model does not generate or edit images of the size, the message names what it supports.
        /// </summary>
        /// <param name="width">The image width.</param>
        /// <param name="height">The image height.</param>
        /// <param name="referenceCount">The reference images of an edit, zero for text to image.</param>
        public void ThrowIfSizeNotSupported(int width, int height, int referenceCount)
        {
            if (NativeApi.sf_image_size_supported(Handle, width, height, referenceCount) < 0)
                throw new ArgumentException(NativeApi.PtrToString(NativeApi.sf_last_error()));
        }


        /// <summary>
        /// Generates an image. With input images the image is edited: every input is centre cropped and resized to the output size.
        /// The LoRAs of the options are merged into the weights first when they differ from the last image's.
        /// </summary>
        /// <param name="options">The options, the width and height are multiples of <see cref="FastFlowLMDiffusionContext.SizeStep"/>.</param>
        /// <param name="stageCallback">The callback that receives each stage as it starts: text, encode, step or decode, the step and the step count.</param>
        /// <param name="cancellationToken">The cancellation token, an image stops between its stages.</param>
        public ImageTensor Generate(GenerateImageOptions options, Action<string, int, int> stageCallback, CancellationToken cancellationToken)
        {
            // Validate
            var width = options.Width;
            var height = options.Height;
            var referenceCount = options.InputImages?.Count ?? 0;
            ThrowIfStepsNotSupported(options.Steps, nameof(options));
            ThrowIfSamplingNotSupported(options.GuidanceScale, options.Sampler, options.Scheduler, nameof(options));
            if (referenceCount > 0 && !SamplingSupport.HasFlag(SamplingSupport.Reference))
                throw new ArgumentException("The model does not edit images from reference images.", nameof(options));
            if (options.StartImage is not null)
            {
                if (!SamplingSupport.HasFlag(SamplingSupport.StartImage))
                    throw new ArgumentException("The model has no VAE encoder, image to image is not supported.", nameof(options));
                if (!(options.Strength > 0 && options.Strength <= 1))
                    throw new ArgumentException($"The strength is above 0 and up to 1, {options.Strength} is not supported.", nameof(options));
            }
            else if (options.MaskImage is not null)
            {
                throw new ArgumentException("A mask needs a start image to inpaint.", nameof(options));
            }
            ThrowIfSizeNotSupported(width, height, referenceCount);

            // Prompt
            var promptTokens = CountTokens(options.Prompt);
            if (promptTokens > MaxPromptTokens)
                Logger?.LogWarning("[FastFlowLM] The prompt is {PromptTokens} tokens, the model reads the first {MaxPromptTokens}.", promptTokens, MaxPromptTokens);

            // LoRA
            SetLoras(options.Loras, nameof(options));

            // Reference, start and mask images, centre cropped to the output size
            var referencePixels = referenceCount == 0 ? null : options.InputImages.SelectMany(x => WritePixels(x, width, height)).ToArray();
            var startPixels = options.StartImage is null ? null : WritePixels(options.StartImage, width, height);
            var maskPixels = options.MaskImage is null ? null : WriteMask(options.MaskImage, width, height);

            // Generate
            var pixels = new byte[checked(width * height * 3)];
            fixed (byte* promptPointer = Utf8(options.Prompt ?? string.Empty))
            fixed (byte* negativePointer = GetNegativePrompt(options.NegativePrompt, options.GuidanceScale))
            fixed (byte* referencePointer = referencePixels)
            fixed (byte* startPointer = startPixels)
            fixed (byte* maskPointer = maskPixels)
            {
                var request = new NativeApi.ImageRequest
                {
                    Prompt = promptPointer,
                    Width = width,
                    Height = height,
                    Steps = options.Steps,
                    Seed = (ulong)Math.Max(0, options.Seed),
                    Reference = referencePointer,
                    ReferenceCount = referenceCount,
                    Sampling = CreateSampling(negativePointer, options.GuidanceScale, options.Sampler, options.Scheduler),
                    StartImage = startPointer,
                    Strength = startPointer is null ? 0 : options.Strength,
                    Mask = maskPointer
                };
                Generate(static (model, data, onProgress, user, buffer, ref size) => NativeApi.sf_image_generate(model, (NativeApi.ImageRequest*)data, onProgress, user, (byte*)buffer, ref size), &request, pixels, "generate the image", stageCallback, cancellationToken);
            }

            // Result
            return ReadPixels(pixels, width, height);
        }


        /// <summary>
        /// Gets the image the model is heading for as a small picture, an eighth of the image each way.
        /// For the stage callback of <see cref="Generate"/>, from the second step on.
        /// </summary>
        /// <returns>The preview, or <c>null</c> when the image has none yet.</returns>
        public ImageTensor GetPreview()
        {
            var count = 0;
            var result = NativeApi.sf_image_preview(Handle, null, ref count, out var width, out var height);
            if (result != NativeApi.ErrorBuffer || count <= 0)
                return null;

            var pixels = new byte[count];
            fixed (byte* pixelPointer = pixels)
            {
                if (NativeApi.sf_image_preview(Handle, pixelPointer, ref count, out width, out height) < 0)
                    return null;
            }
            return ReadPixels(pixels, width, height);
        }


        /// <summary>
        /// Reads the sizes, the prompt limit and the size limits of the model.
        /// </summary>
        protected override void ReadInfo()
        {
            Sizes = GetSizes(false);
            EditSizes = GetSizes(true);
            MaxPromptTokens = NativeApi.ThrowOnError(NativeApi.sf_image_max_prompt_tokens(Handle), "read the prompt limit");
            ReadSizeLimits();
        }


        /// <summary>
        /// Writes an image as interleaved RGB bytes at the output size, centre cropped and resized when its size differs.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="width">The output width.</param>
        /// <param name="height">The output height.</param>
        private static byte[] WritePixels(ImageTensor image, int width, int height)
        {
            return MediaBuffers.WritePixels(image.Width != width || image.Height != height ? image.ResizeImage(width, height, ResizeMode.Crop, ResizeMethod.Bicubic) : image);
        }


        /// <summary>
        /// Writes a mask as one byte per pixel at the output size, centre cropped and resized as the start image is.
        /// The red channel is the mask, as StableDiffusion.cpp reads it: 255 is made anew, 0 is kept.
        /// </summary>
        /// <param name="mask">The mask image.</param>
        /// <param name="width">The output width.</param>
        /// <param name="height">The output height.</param>
        private static byte[] WriteMask(ImageTensor mask, int width, int height)
        {
            var pixels = WritePixels(mask, width, height);
            var result = new byte[width * height];
            for (int i = 0; i < result.Length; i++)
                result[i] = pixels[i * 3];

            return result;
        }


        /// <summary>
        /// Gets the sizes the model generates or edits at.
        /// </summary>
        /// <param name="isEdit">Whether to get the sizes of edits.</param>
        private int[] GetSizes(bool isEdit)
        {
            var sizes = stackalloc int[MaxSizes];
            var count = MaxSizes;
            NativeApi.ThrowOnError(NativeApi.sf_image_sizes(Handle, isEdit ? 1 : 0, sizes, ref count), "read the image sizes");
            return new ReadOnlySpan<int>(sizes, count).ToArray();
        }
    }
}
