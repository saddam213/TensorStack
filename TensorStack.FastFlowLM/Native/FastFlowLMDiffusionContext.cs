using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.FastFlowLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// A diffusion model (image, audio or video) loaded through the StrixFlow library: what the contexts of the three have in common.
    /// </summary>
    internal abstract unsafe class FastFlowLMDiffusionContext : IDisposable
    {
        private const int TokenPixels = 256; // sf_image_limits counts tokens of 16 x 16 pixels
        private readonly FastFlowLMImageSafeHandle _handle;
        private (string Path, float Strength)[] _loras = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMDiffusionContext"/> class: loads the model and reads what it supports.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="kernelsDirectory">The folder of the kernel set of the model, null for the set built into StrixFlow.dll (open_kernels in the model folder first when STRIXFLOW_LOCAL_KERNELS is set).</param>
        /// <param name="componentPaths">The folders a weight file or tokenizer the model folder does not hold is looked for in, in order; null for none.</param>
        /// <param name="kind">The kind of model for error messages: image, audio or video.</param>
        /// <param name="isLowMemory">Load each part of the model when a run needs it and unload it after, instead of keeping everything loaded.</param>
        /// <param name="logger">The logger.</param>
        protected FastFlowLMDiffusionContext(string modelDirectory, string kernelsDirectory, IReadOnlyList<string> componentPaths, string kind, bool isLowMemory, ILogger logger)
        {
            Logger = logger;
            var model = LoadModel(modelDirectory, kernelsDirectory, componentPaths, kind, isLowMemory);
            _handle = new FastFlowLMImageSafeHandle(model);
            try
            {
                ReadInfo();
                DefaultSteps = NativeApi.ThrowOnError(NativeApi.sf_image_default_steps(model), "read the step count");
                MaxSteps = NativeApi.ThrowOnError(NativeApi.sf_image_max_steps(model), "read the step limit");
                NativeApi.ThrowOnError(NativeApi.sf_image_sampling_info(model, out var guidance, out var support), "read the sampling");
                DefaultGuidance = guidance;
                SamplingSupport = (SamplingSupport)support;
            }
            catch (Exception)
            {
                _handle.Dispose();
                throw;
            }
        }


        /// <summary>
        /// Loads the model through sf_image_load_paths, with the component folders as UTF-8 strings.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="kernelsDirectory">The folder of the kernel set, or null.</param>
        /// <param name="componentPaths">The component folders, or null.</param>
        /// <param name="kind">The kind of model for error messages.</param>
        /// <param name="isLowMemory">Whether the model loads its parts when a run needs them.</param>
        private static nint LoadModel(string modelDirectory, string kernelsDirectory, IReadOnlyList<string> componentPaths, string kind, bool isLowMemory)
        {
            var paths = componentPaths?.Where(path => !string.IsNullOrEmpty(path)).ToArray() ?? [];
            var pointers = new nint[paths.Length];
            try
            {
                for (var i = 0; i < paths.Length; i++)
                    pointers[i] = Marshal.StringToCoTaskMemUTF8(paths[i]);

                fixed (nint* first = pointers)
                {
                    NativeApi.ThrowOnError(NativeApi.sf_image_load_paths(modelDirectory, kernelsDirectory, first, paths.Length, isLowMemory ? 1 : 0, out var model), $"load the {kind} model");
                    return model;
                }
            }
            finally
            {
                foreach (var pointer in pointers)
                    Marshal.FreeCoTaskMem(pointer);
            }
        }


        public int DefaultSteps { get; }
        public int MaxSteps { get; }
        public float DefaultGuidance { get; }
        public SamplingSupport SamplingSupport { get; }
        public int SizeStep { get; private set; }
        public int MinSize { get; private set; }
        public int MaxPixels { get; private set; }
        protected nint Handle => _handle.DangerousGetHandle();
        protected ILogger Logger { get; }

        /// <summary>
        /// A generate call of the library: the request, the stage callback and its user value, and the output buffer and its size,
        /// in elements, that the call reports when the buffer is null.
        /// </summary>
        protected delegate int GenerateCall(nint model, void* request, delegate* unmanaged[Cdecl]<nint, int, int, nint, int> onProgress, nint user, void* output, ref int count);


        /// <summary>
        /// Gets the step count of a generation.
        /// </summary>
        /// <param name="steps">The denoising steps asked for, 0 for the step count of the model.</param>
        public int GetStepCount(int steps)
        {
            return steps > 0 ? steps : DefaultSteps;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _handle.Dispose();
        }


        /// <summary>
        /// Reads what the model supports once it is loaded, before the step counts.
        /// </summary>
        protected abstract void ReadInfo();


        /// <summary>
        /// Reads the size limits of the model: the size step, the smallest side and the most pixels.
        /// </summary>
        protected void ReadSizeLimits()
        {
            NativeApi.ThrowOnError(NativeApi.sf_image_limits(Handle, out var sizeStep, out var minSize, out var maxTokens), "read the size limits");
            SizeStep = sizeStep;
            MinSize = minSize;
            MaxPixels = maxTokens * TokenPixels;
        }


        /// <summary>
        /// Throws if the model does not run the step count.
        /// </summary>
        /// <param name="steps">The denoising steps, 0 for the step count of the model.</param>
        /// <param name="paramName">The name of the parameter the steps came with.</param>
        protected void ThrowIfStepsNotSupported(int steps, string paramName)
        {
            if (steps < 0 || steps > MaxSteps)
                throw new ArgumentException($"The model runs 1 to {MaxSteps} steps, {steps} is not supported.", paramName);

            // A model distilled to a fixed step grid runs that grid only
            if (steps > 0 && steps != DefaultSteps && !SamplingSupport.HasFlag(SamplingSupport.Scheduler))
                throw new ArgumentException($"The model is distilled to {DefaultSteps} steps and runs those only, {steps} is not supported.", paramName);
        }


        /// <summary>
        /// Throws if the model does not take the guidance, sampler or scheduler.
        /// </summary>
        /// <param name="guidanceScale">The guidance scale, 0 for the model's own, up to 1 for none.</param>
        /// <param name="sampler">The sampler.</param>
        /// <param name="scheduler">The scheduler.</param>
        /// <param name="paramName">The name of the parameter the values came with.</param>
        protected void ThrowIfSamplingNotSupported(float guidanceScale, SamplerType sampler, SchedulerType scheduler, string paramName)
        {
            if (!(guidanceScale >= 0))
                throw new ArgumentException($"The guidance scale is 0 for the model's own, or above 0, {guidanceScale} is not supported.", paramName);
            if (guidanceScale > 1 && !SamplingSupport.HasFlag(SamplingSupport.Guidance))
                throw new ArgumentException($"The model is distilled to run without guidance, a guidance scale of {guidanceScale} is not supported.", paramName);
            if (!Enum.IsDefined(sampler))
                throw new ArgumentException($"The sampler {sampler} is not supported.", paramName);
            if (!Enum.IsDefined(scheduler))
                throw new ArgumentException($"The scheduler {scheduler} is not supported.", paramName);
            if (scheduler != SchedulerType.Default && !SamplingSupport.HasFlag(SamplingSupport.Scheduler))
                throw new ArgumentException($"The model is distilled to a fixed step grid and runs its own scheduler, {scheduler} is not supported.", paramName);
        }


        /// <summary>
        /// Merges LoRA files into the weights of the model when the selection differs from the last request's, a LoRA of strength 0 is left out.
        /// </summary>
        /// <param name="loras">The LoRA files and their strengths, null or empty for none.</param>
        /// <param name="paramName">The name of the parameter the LoRAs came with.</param>
        protected void SetLoras(IReadOnlyList<LoraOptions> loras, string paramName)
        {
            var selection = (loras ?? []).Where(x => x.Strength != 0).Select(x => (x.Path, x.Strength)).ToArray();
            if (selection.SequenceEqual(_loras))
                return;

            // A merge that fails leaves the model without LoRA: the next request merges its selection again
            var timestamp = Stopwatch.GetTimestamp();
            _loras = [];
            var (merged, skipped) = MergeLoras(selection);
            _loras = selection;
            Logger?.LogInformation("[FastFlowLM] LoRA merged, Files: {Files}, Merged: {Merged}, Skipped: {Skipped}, Elapsed: {Elapsed:c}", selection.Length, merged, skipped, Stopwatch.GetElapsedTime(timestamp));
            if (selection.Length > 0 && merged == 0)
                throw new ArgumentException("The LoRA has no weights for this model.", paramName);
        }


        /// <summary>
        /// Merges LoRA files into the weights of the model, replacing the LoRAs of the last call. An empty list takes them out.
        /// </summary>
        /// <param name="loras">The safetensors files and their strengths.</param>
        /// <returns>The weight pairs merged and the modules of the files that have no place in the model.</returns>
        private (int Merged, int Skipped) MergeLoras(IReadOnlyList<(string Path, float Strength)> loras)
        {
            var count = loras?.Count ?? 0;
            var paths = new nint[count];
            var strengths = new float[count];
            try
            {
                for (int i = 0; i < count; i++)
                {
                    paths[i] = Marshal.StringToCoTaskMemUTF8(loras[i].Path);
                    strengths[i] = loras[i].Strength;
                }

                fixed (nint* pathPointer = paths)
                fixed (float* strengthPointer = strengths)
                {
                    NativeApi.ThrowOnError(NativeApi.sf_image_set_loras(Handle, (byte**)pathPointer, strengthPointer, count, out var merged, out var skipped), "merge the LoRA");
                    return (merged, skipped);
                }
            }
            finally
            {
                foreach (var path in paths)
                    Marshal.FreeCoTaskMem(path);
            }
        }


        /// <summary>
        /// Gets whether a request runs guidance, which only then reads its negative prompt.
        /// </summary>
        /// <param name="guidanceScale">The guidance scale, 0 for the model's own, up to 1 for none.</param>
        protected bool IsGuided(float guidanceScale)
        {
            return (guidanceScale > 0 ? guidanceScale : DefaultGuidance) > 1;
        }


        /// <summary>
        /// Encodes the negative prompt of a request for a native call, to pin with fixed: null when the request runs without guidance
        /// or has no negative prompt, the model then takes its empty condition.
        /// </summary>
        /// <param name="negativePrompt">The negative prompt.</param>
        /// <param name="guidanceScale">The guidance scale, 0 for the model's own, up to 1 for none.</param>
        protected byte[] GetNegativePrompt(string negativePrompt, float guidanceScale)
        {
            return IsGuided(guidanceScale) && !string.IsNullOrWhiteSpace(negativePrompt) ? Utf8(negativePrompt) : null;
        }


        /// <summary>
        /// Creates the sampling of a native request.
        /// </summary>
        /// <param name="negativePrompt">The pinned negative prompt from <see cref="GetNegativePrompt"/>, null for none.</param>
        /// <param name="guidanceScale">The guidance scale, 0 for the model's own, up to 1 for none.</param>
        /// <param name="sampler">The sampler.</param>
        /// <param name="scheduler">The scheduler.</param>
        protected static NativeApi.Sampling CreateSampling(byte* negativePrompt, float guidanceScale, SamplerType sampler, SchedulerType scheduler)
        {
            return new NativeApi.Sampling
            {
                Negative = negativePrompt,
                Guidance = guidanceScale,
                Sampler = (int)sampler,
                Scheduler = (int)scheduler
            };
        }


        /// <summary>
        /// Generates into a buffer whose size is known.
        /// </summary>
        /// <typeparam name="T">The element type of the output.</typeparam>
        /// <param name="generate">The generate call of the library.</param>
        /// <param name="request">The request.</param>
        /// <param name="output">The output buffer.</param>
        /// <param name="operation">What the call does, for the error message.</param>
        /// <param name="stageCallback">The callback that receives each stage as it starts.</param>
        /// <param name="cancellationToken">The cancellation token, the call stops between its stages.</param>
        /// <returns>The elements the call wrote.</returns>
        protected int Generate<T>(GenerateCall generate, void* request, T[] output, string operation, Action<string, int, int> stageCallback, CancellationToken cancellationToken) where T : unmanaged
        {
            using (var callback = new NativeCallback(cancellationToken, stageCallback))
            {
                fixed (T* outputPointer = output)
                {
                    var count = output.Length;
                    var result = generate(Handle, request, NativeCallback.Stage, callback.User, outputPointer, ref count);
                    if (result == NativeApi.ErrorCancelled)
                        throw new OperationCanceledException(cancellationToken);

                    NativeApi.ThrowOnError(result, operation);
                    return count;
                }
            }
        }


        /// <summary>
        /// Generates into a buffer the call sizes: the buffer size first (the call reports it), then the output.
        /// </summary>
        /// <typeparam name="T">The element type of the output.</typeparam>
        /// <param name="generate">The generate call of the library.</param>
        /// <param name="request">The request.</param>
        /// <param name="operation">What the call does, for the error message.</param>
        /// <param name="stageCallback">The callback that receives each stage as it starts.</param>
        /// <param name="cancellationToken">The cancellation token, the call stops between its stages.</param>
        /// <param name="count">The elements the call wrote.</param>
        /// <returns>The output.</returns>
        protected T[] Generate<T>(GenerateCall generate, void* request, string operation, Action<string, int, int> stageCallback, CancellationToken cancellationToken, out int count) where T : unmanaged
        {
            // Size
            count = 0;
            var result = generate(Handle, request, null, 0, null, ref count);
            if (result != NativeApi.ErrorBuffer)
                NativeApi.ThrowOnError(result, operation);

            // Generate
            var output = new T[count];
            count = Generate(generate, request, output, operation, stageCallback, cancellationToken);
            return output;
        }


        /// <summary>
        /// Encodes a string as null terminated UTF-8 for a native call, to pin with fixed.
        /// </summary>
        /// <param name="text">The text, null stays null.</param>
        protected static byte[] Utf8(string text)
        {
            if (text is null)
                return null;

            var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
            Encoding.UTF8.GetBytes(text, bytes);
            return bytes;
        }


        /// <summary>
        /// Reads an image from interleaved RGB bytes, row by row.
        /// </summary>
        /// <param name="pixels">The pixels, width * height * 3 bytes.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        protected static ImageTensor ReadPixels(byte[] pixels, int width, int height)
        {
            return ReadPixels(pixels, 0, width, height);
        }


        /// <summary>
        /// Reads an image from interleaved RGB bytes, row by row, starting at an offset (a frame of a video).
        /// </summary>
        /// <param name="pixels">The pixels, at least offset + width * height * 3 bytes.</param>
        /// <param name="offset">The offset of the image's first byte.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        protected static ImageTensor ReadPixels(byte[] pixels, long offset, int width, int height)
        {
            var channelSize = width * height;
            var tensor = new ImageTensor(height, width, uninitialized: true);
            tensor.GetChannel(4).Fill(1f);
            var destination = tensor.Memory;
            Parallel.For(0, height, y =>
            {
                var span = destination.Span;
                var source = pixels.AsSpan(checked((int)(offset + (long)y * width * 3)), width * 3);
                var rowStart = y * width;
                for (int x = 0; x < width; x++)
                {
                    span[rowStart + x] = source[x * 3].NormalizeToFloat();
                    span[channelSize + rowStart + x] = source[x * 3 + 1].NormalizeToFloat();
                    span[channelSize * 2 + rowStart + x] = source[x * 3 + 2].NormalizeToFloat();
                }
            });
            return tensor;
        }
    }
}
