// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Common
{
    /// <summary>
    /// The vision encoder output joined with the text embeds.
    /// </summary>
    /// <param name="Embeds">The image features followed by the text embeds.</param>
    /// <param name="Mask">The attention mask covering both.</param>
    public record VisionResult(Tensor<float> Embeds, Tensor<long> Mask);
}
