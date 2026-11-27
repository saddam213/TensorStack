using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    /// <summary>
    /// Builds the DGL scripts that upscale one window of video frames.
    /// Each script takes the U8 frames [C,W,H,T] as <see cref="InputName"/> and returns the upscaled U8 frames as <see cref="OutputName"/>.
    /// Adapted from the SeedVR2 and RelayVSR examples in the stable-diffusion.cpp DGL documentation.
    /// </summary>
    internal static class VideoUpscaleScript
    {
        public const string InputName = "frames";
        public const string OutputName = "video";

        private const string SeedVR2Functions = """
            fn prepare_seedvr2_frames(frames, width, height, count) {
                aligned_width = math::ceil_div(width, 16) * 16
                aligned_height = math::ceil_div(height, 16) * 16
                padded_count = math::ceil_div(count - 1, 4) * 4 + 1
                planar = tensor::permute(tensor::cast(frames, "f32"), axes = [1, 2, 3, 0])
                pixels = tensor::div(planar, 255.0)
                scaled = tensor::clamp(tensor::interpolate(pixels, [width, height], mode = "bicubic"), min = 0, max = 1)
                padded = tensor::pad(scaled, [0, aligned_width - width, 0, aligned_height - height])
                tail = tensor::full([padded_count - count], count - 1, dtype = "i64")
                indices = tensor::concat([tensor::arange(0, count), tail], axis = 0)
                extended = tensor::index_select(padded, axis = 2, indices = indices)
                return tensor::reshape(extended, [aligned_width, aligned_height, padded_count, 3, 1])
            }

            fn upscale_window(frames, dit, vae, embedding, factor, rng) {
                shape = tensor::shape(frames)
                width = shape[1] * factor
                height = shape[2] * factor
                count = shape[3]
                pixels = prepare_seedvr2_frames(frames, width, height, count)
                encoded = vae_encode(vae, pixels, rng = rng, posterior = "mode")
                condition_latent = vae_to_dit_latents(vae, encoded)
                encoded_shape = tensor::shape(encoded)
                mask_shape = [encoded_shape[0], encoded_shape[1], encoded_shape[2], 1, encoded_shape[4]]
                mask = tensor::full(mask_shape, 1)
                condition = { crossattn = embedding, concat = tensor::concat([condition_latent, mask], axis = 3) }
                noise = tensor::randn_like(condition_latent, rng = rng)
                sigmas = tensor::vector([1.0, 0.0])
                sampling_predictor = predictor(dit, condition)
                latent = sample(noise, sigmas, predict = sampling_predictor, method = "euler", rng = rng)
                decoded = vae_decode(vae, dit_to_vae_latents(vae, latent), dtype = "f32")
                cropped = tensor::crop(decoded, axes = [0, 1, 2], start = [0, 0, 0], size = [width, height, count])
                planar = tensor::reshape(cropped, [width, height, count, 3])
                return tensor::cast(tensor::mul(tensor::permute(planar, axes = [3, 0, 1, 2]), 255.0), "u8")
            }

            """;

        private const string RelayVSRFunctions = """
            fn keyframe_indices(frames, stride) {
                count = tensor::shape(frames)[3]
                last = count - 1
                regular = tensor::arange(0, last, step = stride)
                return tensor::concat([regular, tensor::vector([last], dtype = "i64")], axis = 0)
            }

            fn upscale_window(frames, dit, flash, rng, window_size) {
                indices = keyframe_indices(frames, stride = window_size - 1)
                keyframes = tensor::index_select(frames, axis = 3, indices = indices)
                positive = { crossattn = relayvsr::positive_embedding(dit), lq_frames = keyframes }
                base = tensor::zeros(relayvsr::latent_shape(dit, keyframes))
                noise = tensor::randn_like(base, rng = rng)
                sigmas = tensor::vector([1.0, 0.0])
                positive_predictor = predictor(dit, positive)
                latent = sample(noise, sigmas, predict = positive_predictor, method = "euler", rng = rng)
                return relayvsr::decode(flash, latent, frames, keyframe_indices = indices)
            }

            """;


        /// <summary>
        /// Creates the script that upscales one window of frames.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        /// <param name="seed">The seed.</param>
        /// <param name="windowSize">The window size, RelayVSR only.</param>
        public static string Create(UpscaleOptions options, long seed, int windowSize)
        {
            var isRelayVSR = options.UpscalerType == UpscalerType.RelayVSR;
            var source = new StringBuilder();
            source.AppendLine("# version: 0.0.0");
            source.Append(isRelayVSR ? RelayVSRFunctions : SeedVR2Functions);
            source.AppendLine($"fn main({InputName}) {{");
            source.AppendLine($"    dit = {CreateLoader("load_dit", options.DiffusionModelPath, options, "diffusion")}");
            source.AppendLine($"    vae = {CreateLoader("load_vae", options.VaePath, options, "vae")}");
            source.AppendLine($"    rng = make_rng(\"cuda\", seed = {seed.ToString(CultureInfo.InvariantCulture)})");
            if (isRelayVSR)
            {
                source.AppendLine($"    window_size = {windowSize.ToString(CultureInfo.InvariantCulture)}");
                source.AppendLine($"    return {{ {OutputName} = upscale_window({InputName}, dit, vae, rng, window_size) }}");
            }
            else
            {
                source.AppendLine($"    factor = {Math.Max(1, options.ScaleFactor).ToString(CultureInfo.InvariantCulture)}");
                source.AppendLine("    embedding = seedvr2::positive_embedding(dit)");
                source.AppendLine($"    return {{ {OutputName} = upscale_window({InputName}, dit, vae, embedding, factor, rng) }}");
            }
            source.AppendLine("}");
            return source.ToString();
        }


        /// <summary>
        /// Creates a model loader call, settings left empty keep the library default.
        /// </summary>
        /// <param name="function">The loader function.</param>
        /// <param name="path">The model path.</param>
        /// <param name="options">The upscale options.</param>
        /// <param name="component">The component the per-component settings are read for, "diffusion" or "vae".</param>
        private static string CreateLoader(string function, string path, UpscaleOptions options, string component)
        {
            var loader = new StringBuilder();
            loader.Append($"{function}({ToLiteral(path)}");
            AppendArgument(loader, "backend", GetComponentValue(options.Backend, component));
            AppendArgument(loader, "params_backend", GetComponentValue(options.ParamsBackend, component));
            AppendArgument(loader, "flash_attn_mode", GetComponentValue(options.FlashAttnMode, component));
            AppendArgument(loader, "conv_direct_mode", GetComponentValue(options.ConvDirectMode, component));
            loader.Append(')');
            return loader.ToString();
        }


        /// <summary>
        /// Appends a named string argument, empty values are skipped.
        /// </summary>
        /// <param name="loader">The loader call.</param>
        /// <param name="name">The argument name.</param>
        /// <param name="value">The value.</param>
        private static void AppendArgument(StringBuilder loader, string name, string value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            loader.Append($", {name} = {ToLiteral(value)}");
        }


        /// <summary>
        /// Gets a component's value from a "*=a,vae=b" list, falling back to the "*" entry, a plain value applies to every component.
        /// </summary>
        /// <param name="values">The values.</param>
        /// <param name="component">The component.</param>
        private static string GetComponentValue(string values, string component)
        {
            if (string.IsNullOrWhiteSpace(values))
                return null;
            if (!values.Contains('='))
                return values.Trim();

            var fallback = default(string);
            foreach (var entry in values.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = entry.IndexOf('=');
                if (separator <= 0)
                    continue;

                var key = entry[..separator].Trim();
                var value = entry[(separator + 1)..].Trim();
                if (key.Equals(component, StringComparison.OrdinalIgnoreCase))
                    return value;
                if (key == "*")
                    fallback = value;
            }
            return fallback;
        }


        /// <summary>
        /// Creates a DGL string literal, strings use JSON escaping.
        /// </summary>
        /// <param name="value">The value.</param>
        private static string ToLiteral(string value)
        {
            return JsonSerializer.Serialize(value ?? string.Empty);
        }
    }
}
