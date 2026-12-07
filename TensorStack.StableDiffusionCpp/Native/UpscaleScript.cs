using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TensorStack.StableDiffusionCpp.Common;

namespace TensorStack.StableDiffusionCpp.Native
{
    /// <summary>
    /// Builds the DGL scripts that upscale one window of video frames or one image.
    /// A video script takes the U8 frames [C,W,H,T] as <see cref="VideoInputName"/> and returns the upscaled U8 frames as <see cref="VideoOutputName"/>.
    /// An image script takes the U8 RGB image [C,W,H] as <see cref="ImageInputName"/> and returns the upscaled U8 image as <see cref="ImageOutputName"/>.
    /// Adapted from the SeedVR2, RelayVSR, Kandinsky ImageSR and ESRGAN examples in the stable-diffusion.cpp DGL documentation.
    /// </summary>
    internal static class UpscaleScript
    {
        public const string VideoInputName = "frames";
        public const string VideoOutputName = "video";
        public const string ImageInputName = "source";
        public const string ImageOutputName = "upscaled";
        private const string EsrganComponent = "upscaler";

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

        private const string KandinskyImageSRFunctions = """
            fn double_angle(weight, step) {
                return tensor::mul(weight, tensor::affine(weight, scale = -4, offset = 4))
            }

            fn hann_window() {
                angle = tensor::mul(tensor::cast(tensor::arange(0, 1024), "f32"), 3.141592653589793 / 32768)
                squared = tensor::mul(angle, angle)
                sine = tensor::mul(angle, tensor::add(1, tensor::mul(squared, tensor::affine(squared, scale = 1 / 120, offset = -1 / 6))))
                return fold([0, 1, 2, 3, 4], tensor::mul(sine, sine), process = double_angle)
            }

            fn boundary_window(window, index, count) {
                left = tensor::full([512], 1 - math::min(1, index))
                right = tensor::full([512], 1 - math::min(1, count - index - 1))
                return tensor::maximum(window, tensor::concat([left, right], axis = 0))
            }

            fn pad_indices(length, tile) {
                padded = length + tile - math::min(length, tile)
                indices = tensor::cast(tensor::arange(0, padded), "f64")
                return tensor::cast(tensor::clamp(indices, 0, length - 1), "i64")
            }

            fn upscale_tile(state, index, pixels, geometry, predict, vae, rng, sigmas, window) {
                cols = geometry.cols
                row = math::floor(index / cols)
                col = index - row * cols
                side = geometry.side
                left = math::min(col * geometry.stride, geometry.width - side)
                top = math::min(row * geometry.stride, geometry.height - side)
                tile = tensor::crop(pixels, axes = [0, 1], start = [left, top], size = [side, side])
                enlarged = tensor::clamp(tensor::interpolate(tile, [1024, 1024], mode = "bicubic"), 0, 1)
                encoded = vae_encode(vae, enlarged, rng = rng, posterior = "mode")
                latent = tensor::mul(encoded, 0.3611)
                restored = sample(latent, sigmas, predict = predict, method = "euler", rng = rng)
                decoded = vae_decode(vae, tensor::div(restored, 0.3611), dtype = "f32")
                wx = boundary_window(window, col, cols)
                wy = boundary_window(window, row, geometry.rows)
                weight = tensor::mul(wx, tensor::reshape(wy, [1, 1024]))
                x = left * geometry.factor
                y = top * geometry.factor
                pad = [x, geometry.width * geometry.factor - x - 1024, y, geometry.height * geometry.factor - y - 1024]
                return {
                    pixels = tensor::add(state.pixels, tensor::pad(tensor::mul(decoded, weight), pad)),
                    weights = tensor::add(state.weights, tensor::pad(weight, pad))
                }
            }

            fn upscale_image(source, dit, vae, factor, timestep, rng) {
                input = image::to_f32(source, channels = 3)
                shape = tensor::shape(input)
                side = math::floor(1024 / factor)
                stride = math::floor(3 * side / 4)
                padded_x = tensor::index_select(input, axis = 0, indices = pad_indices(shape[0], side))
                pixels = tensor::index_select(padded_x, axis = 1, indices = pad_indices(shape[1], side))
                padded = tensor::shape(pixels)
                width = padded[0]
                height = padded[1]
                cols = 1 + math::ceil_div(width - side, stride)
                rows = 1 + math::ceil_div(height - side, stride)
                geometry = {width = width, height = height, cols = cols, rows = rows, side = side, stride = stride, factor = factor}
                initial = {pixels = tensor::zeros([width * factor, height * factor, 3, 1]), weights = tensor::zeros([width * factor, height * factor])}
                tiles = tensor::to_list(tensor::arange(0, cols * rows))
                sum = fold(tiles, initial, process = upscale_tile, pixels = pixels, geometry = geometry, predict = predictor(dit, {}),
                           vae = vae, rng = rng, sigmas = tensor::vector([timestep, 0.0]), window = hann_window())
                cropped = tensor::crop(tensor::div(sum.pixels, sum.weights), axes = [0, 1], start = [0, 0], size = [shape[0] * factor, shape[1] * factor])
                return image::to_u8(cropped)
            }

            """;


        /// <summary>
        /// Creates the script that upscales one image, Kandinsky ImageSR.
        /// The image is upscaled in overlapping 1024 pixel tiles with one Euler step at the timestep the checkpoint was calibrated for.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        public static string CreateImage(UpscaleOptions options)
        {
            var factor = GetImageScaleFactor(options);
            var source = new StringBuilder();
            source.AppendLine("# version: 0.0.0");
            source.Append(KandinskyImageSRFunctions);
            source.AppendLine($"fn main({ImageInputName}) {{");
            source.AppendLine($"    dit = {CreateLoader("load_dit", options.DiffusionModelPath, options, "diffusion", null)}");
            source.AppendLine($"    vae = {CreateLoader("load_vae", options.VaePath, options, "vae", "flux")}");
            source.AppendLine("    rng = make_rng(\"cuda\", seed = 42)");
            source.AppendLine($"    factor = {factor.ToString(CultureInfo.InvariantCulture)}");
            source.AppendLine($"    timestep = {(factor == 4 ? "0.244" : "0.15")}");
            source.AppendLine($"    return {{ {ImageOutputName} = upscale_image({ImageInputName}, dit, vae, factor, timestep, rng) }}");
            source.AppendLine("}");
            return source.ToString();
        }


        /// <summary>
        /// Creates the script that upscales one image with an ESRGAN model, at the scale of the model.
        /// Images larger than the tile size are upscaled in tiles, settings left empty keep the library default.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        public static string CreateEsrganImage(UpscaleOptions options)
        {
            var loader = new StringBuilder();
            loader.Append($"load_upscaler({ToLiteral(options.ModelPath)}");
            AppendArgument(loader, "backend", GetComponentValue(options.Backend, EsrganComponent));
            AppendArgument(loader, "params_backend", GetComponentValue(options.ParamsBackend, EsrganComponent));
            if (options.TileSize > 0)
                loader.Append($", tile_size = {options.TileSize.ToString(CultureInfo.InvariantCulture)}");
            if (GetComponentValue(options.ConvDirectMode, EsrganComponent) == "on")
                loader.Append(", direct = true");
            loader.Append(')');

            var source = new StringBuilder();
            source.AppendLine("# version: 0.0.0");
            source.AppendLine($"fn main({ImageInputName}) {{");
            source.AppendLine($"    upscaler = {loader}");
            source.AppendLine($"    return {{ {ImageOutputName} = upscale(upscaler, {ImageInputName}) }}");
            source.AppendLine("}");
            return source.ToString();
        }


        /// <summary>
        /// Gets the image scale factor, Kandinsky ImageSR upscales by 2 or 4.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        public static int GetImageScaleFactor(UpscaleOptions options)
        {
            return options.ScaleFactor >= 4 ? 4 : 2;
        }


        /// <summary>
        /// Creates the script that upscales one window of frames.
        /// </summary>
        /// <param name="options">The upscale options.</param>
        /// <param name="seed">The seed.</param>
        /// <param name="windowSize">The window size, RelayVSR only.</param>
        public static string CreateVideo(UpscaleOptions options, long seed, int windowSize)
        {
            var isRelayVSR = options.UpscalerType == UpscalerType.RelayVSR;
            var source = new StringBuilder();
            source.AppendLine("# version: 0.0.0");
            source.Append(isRelayVSR ? RelayVSRFunctions : SeedVR2Functions);
            source.AppendLine($"fn main({VideoInputName}) {{");
            source.AppendLine($"    dit = {CreateLoader("load_dit", options.DiffusionModelPath, options, "diffusion", null)}");
            source.AppendLine($"    vae = {CreateLoader("load_vae", options.VaePath, options, "vae", null)}");
            source.AppendLine($"    rng = make_rng(\"cuda\", seed = {seed.ToString(CultureInfo.InvariantCulture)})");
            if (isRelayVSR)
            {
                source.AppendLine($"    window_size = {windowSize.ToString(CultureInfo.InvariantCulture)}");
                source.AppendLine($"    return {{ {VideoOutputName} = upscale_window({VideoInputName}, dit, vae, rng, window_size) }}");
            }
            else
            {
                source.AppendLine($"    factor = {Math.Max(1, options.ScaleFactor).ToString(CultureInfo.InvariantCulture)}");
                source.AppendLine("    embedding = seedvr2::positive_embedding(dit)");
                source.AppendLine($"    return {{ {VideoOutputName} = upscale_window({VideoInputName}, dit, vae, embedding, factor, rng) }}");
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
        /// <param name="family">The model family, null detects it from the weights.</param>
        private static string CreateLoader(string function, string path, UpscaleOptions options, string component, string family)
        {
            var loader = new StringBuilder();
            loader.Append($"{function}({ToLiteral(path)}");
            AppendArgument(loader, "family", family);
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
