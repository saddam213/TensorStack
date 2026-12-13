using System;

namespace TensorStack.LLM.Common
{
    /// <summary>
    /// The sizes a context that grows as it fills is allocated at: the initial size, then steps of the growth size up to the maximum.
    /// </summary>
    public static class ContextTiers
    {
        private const int Headroom = 1024;

        /// <summary>
        /// Gets the context size to allocate for a number of tokens, with room left to generate.
        /// </summary>
        /// <param name="tokens">The number of tokens in use.</param>
        /// <param name="initialSize">The first context size, 0 or less allocates the maximum at once.</param>
        /// <param name="growthSize">The number of tokens the context grows by, 0 or less grows to the maximum at once.</param>
        /// <param name="maxSize">The maximum context size.</param>
        /// <param name="padding">The multiple the backend allocates context sizes in.</param>
        public static int GetSize(int tokens, int initialSize, int growthSize, int maxSize, int padding = 1)
        {
            if (initialSize <= 0)
                return maxSize;

            var required = (long)tokens + Headroom;
            var contextSize = (long)initialSize;
            if (contextSize < required)
            {
                if (growthSize <= 0)
                    return maxSize;

                var steps = (required - contextSize + growthSize - 1) / growthSize;
                contextSize += steps * growthSize;
            }

            contextSize = (contextSize + padding - 1) / padding * padding;
            return (int)Math.Min(contextSize, maxSize);
        }
    }
}
