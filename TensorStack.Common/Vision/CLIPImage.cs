// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.Common.Tensor;
using TensorPrimitives = System.Numerics.Tensors.TensorPrimitives;

namespace TensorStack.Common.Vision
{
    /// <summary>
    /// CLIPImage class for preprocessing images to prepare them for use with a CLIP model
    /// </summary>
    public class CLIPImage
    {
        /// <summary>
        /// Resizes and normalizes an ImageTensor for CLIP input.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>ImageTensor.</returns>
        public static ImageTensor Process(ImageTensor input, int width = 224, int height = 224, ResizeMode ResizeMode = ResizeMode.Stretch)
        {
            return Process(input, new CLIPImageOptions(width, height, ResizeMode));
        }


        /// <summary>
        /// Resizes and normalizes an ImageTensor for CLIP input.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="options">The options.</param>
        /// <returns>ImageTensor.</returns>
        public static ImageTensor Process(ImageTensor input, CLIPImageOptions options)
        {
            options ??= new CLIPImageOptions();
            var resultTensor = input.ResizeImage(options.Width, options.Height, options.ResizeMode, options.ResizeMethod);
            for (int channel = 0; channel < 3; channel++)
            {
                var channelSpan = resultTensor.GetChannel(channel + 1);
                TensorPrimitives.Subtract(channelSpan, options.Mean[channel], channelSpan);
                TensorPrimitives.Divide(channelSpan, options.StdDev[channel], channelSpan);
            }
            return resultTensor;
        }
    }
}
