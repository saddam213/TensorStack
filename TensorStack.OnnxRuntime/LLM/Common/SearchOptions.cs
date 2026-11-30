// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
namespace TensorStack.OnnxRuntime.LLM.Common
{
    public record SearchOptions : GenerateOptions
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SearchOptions"/> class.
        /// </summary>
        public SearchOptions() { }

        /// <summary>
        /// Initializes a new instance of the <see cref="SearchOptions"/> class from generate options.
        /// </summary>
        /// <param name="options">The options to copy.</param>
        public SearchOptions(GenerateOptions options) : base(options) { }
    }
}
