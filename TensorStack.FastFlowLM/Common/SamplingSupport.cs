using System;

namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// What an image, audio or video model takes beyond its own sampling, SF_SAMPLING_* of StrixFlow.h.
    /// </summary>
    [Flags]
    public enum SamplingSupport
    {
        None = 0,

        /// <summary>
        /// A guidance scale above 1, with a negative prompt.
        /// </summary>
        Guidance = 1,

        /// <summary>
        /// A scheduler and step count of the caller's choice, the model is not distilled to a fixed step grid.
        /// </summary>
        Scheduler = 2,

        /// <summary>
        /// Image to image from a start image, the model has a VAE encoder.
        /// </summary>
        StartImage = 4,

        /// <summary>
        /// Edits from reference images.
        /// </summary>
        Reference = 8
    }
}
