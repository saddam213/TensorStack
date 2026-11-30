// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Common;

namespace TensorStack.OnnxRuntime.LLM.Sampler
{
    public sealed class LogProbabilitySampler : SamplerBase
    {
        private readonly int _candidates;

        /// <summary>
        /// Initializes a new instance of the <see cref="LogProbabilitySampler"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="candidates">The number of candidates returned per sample, overrides the topK passed to Sample.</param>
        public LogProbabilitySampler(GenerateOptions options, int candidates)
            : base(options)
        {
            _candidates = Math.Max(1, candidates);
        }


        /// <summary>
        /// Samples the specified logits.
        /// </summary>
        /// <param name="logits">The logits.</param>
        /// <param name="topK">Ignored, the candidate count is set by the constructor.</param>
        /// <param name="topP">Ignored.</param>
        /// <param name="temperature">The temperature.</param>
        /// <returns>The candidates, highest log probability first.</returns>
        public override LogitResult[] Sample(Tensor<float> logits, int topK = 1, float topP = 1f, float temperature = 1f)
        {
            ApplyTemperature(logits, temperature);
            var logSum = LogSumExp(logits.Memory.Span);
            var count = Math.Min(_candidates, logits.Memory.Length);
            var topkLogits = SelectTopK(logits, count);
            var results = new LogitResult[count];
            for (int i = 0; i < count; i++)
            {
                var logProbability = topkLogits.V[0, i] - logSum;
                results[i] = new LogitResult(topkLogits.I[0, i], logProbability) { LogProbability = logProbability };
            }
            return results;
        }
    }
}
