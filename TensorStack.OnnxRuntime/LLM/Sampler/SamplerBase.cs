// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Common;

namespace TensorStack.OnnxRuntime.LLM.Sampler
{
    public abstract class SamplerBase
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SamplerBase"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        protected SamplerBase(GenerateOptions options)
        {
            Options = options;
        }

        protected GenerateOptions Options { get; }


        /// <summary>
        /// Samples the specified logits.
        /// </summary>
        /// <param name="logits">The logits.</param>
        /// <param name="topK">The top k.</param>
        /// <param name="topP">The top p.</param>
        /// <param name="temperature">The temperature.</param>
        public abstract LogitResult[] Sample(Tensor<float> logits, int topK = 1, float topP = 1f, float temperature = 1f);


        /// <summary>
        /// Gets the probabilities of the TopK candidates, softmax over the candidates only.
        /// </summary>
        /// <param name="topkLogits">The topk logits.</param>
        protected static Span<LogitResult> GetProbabilities(TopkResult topkLogits)
        {
            var probabilities = topkLogits.V.SoftMax();
            var logitProbabilities = new LogitResult[probabilities.Dimensions[1]].AsSpan();
            for (int i = 0; i < logitProbabilities.Length; i++)
                logitProbabilities[i] = new LogitResult(topkLogits.I[0, i], probabilities[0, i]);

            return logitProbabilities;
        }


        /// <summary>
        /// Selects the TopK candidates, highest logit first.
        /// </summary>
        /// <param name="logits">The logits [1, vocab].</param>
        /// <param name="topk">The candidate count, clamped to the vocabulary size.</param>
        protected static TopkResult SelectTopK(Tensor<float> logits, int topk)
        {
            var values = logits.Memory.Span;
            topk = Math.Clamp(topk, 1, values.Length);
            var indices = new Tensor<long>([1, topk]);
            var topKLogits = new Tensor<float>([1, topk]);

            // Greedy
            if (topk == 1)
            {
                var best = 0;
                for (int i = 1; i < values.Length; i++)
                {
                    if (values[i] > values[best])
                        best = i;
                }
                indices[0, 0] = best;
                topKLogits[0, 0] = values[best];
                return new TopkResult(indices, topKLogits);
            }

            var queue = new PriorityQueue<int, float>(topk);
            for (int i = 0; i < values.Length; i++)
            {
                if (queue.Count < topk)
                    queue.Enqueue(i, values[i]);
                else if (queue.TryPeek(out _, out var smallest) && values[i] > smallest)
                    queue.EnqueueDequeue(i, values[i]);
            }

            for (int i = topk - 1; i >= 0; i--)
            {
                var index = queue.Dequeue();
                indices[0, i] = index;
                topKLogits[0, i] = values[index];
            }
            return new TopkResult(indices, topKLogits);
        }


        /// <summary>
        /// Selects the TopP candidates and renormalizes their probabilities.
        /// </summary>
        /// <param name="candidates">The candidates, highest probability first.</param>
        /// <param name="topP">The top p.</param>
        protected static Span<LogitResult> SelectTopP(Span<LogitResult> candidates, float topP)
        {
            if (topP >= 1f)
                return candidates;

            var cumulative = 0f;
            var filtered = new List<LogitResult>();
            foreach (var candidate in candidates)
            {
                cumulative += candidate.Score;
                filtered.Add(candidate);
                if (cumulative >= topP)
                    break;
            }

            foreach (var result in filtered)
                result.Score /= cumulative;

            return filtered.ToArray();
        }


        /// <summary>
        /// Sets the log probability of each result over the full vocabulary, used to score sequences.
        /// </summary>
        /// <param name="logits">The logits, after temperature.</param>
        /// <param name="results">The sampled results.</param>
        protected static void SetLogProbabilities(Tensor<float> logits, LogitResult[] results)
        {
            var values = logits.Memory.Span;
            var logSum = LogSumExp(values);
            foreach (var result in results)
                result.LogProbability = values[(int)result.TokenId] - logSum;
        }


        /// <summary>
        /// Computes log(sum(exp(x))) without overflow.
        /// </summary>
        /// <param name="values">The values.</param>
        protected static float LogSumExp(ReadOnlySpan<float> values)
        {
            var max = float.NegativeInfinity;
            for (int i = 0; i < values.Length; i++)
                max = MathF.Max(max, values[i]);

            if (float.IsNegativeInfinity(max))
                return max;

            var sum = 0d;
            for (int i = 0; i < values.Length; i++)
                sum += Math.Exp(values[i] - max);
            return max + (float)Math.Log(sum);
        }


        /// <summary>
        /// Applies the temperature, values of 0 or less are ignored.
        /// </summary>
        /// <param name="logits">The logits.</param>
        /// <param name="temperature">The temperature.</param>
        protected static void ApplyTemperature(Tensor<float> logits, float temperature)
        {
            if (temperature <= 0f || temperature == 1f)
                return;

            var span = logits.Memory.Span;
            for (int i = 0; i < span.Length; i++)
                span[i] /= temperature;
        }
    }


    public record LogitResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LogitResult"/> class.
        /// </summary>
        /// <param name="tokenId">The token identifier.</param>
        /// <param name="score">The sampling probability.</param>
        public LogitResult(long tokenId, float score)
        {
            Score = score;
            TokenId = tokenId;
        }

        public long TokenId { get; }

        /// <summary>
        /// Gets or sets the sampling probability (renormalized over the TopK/TopP candidates).
        /// </summary>
        public float Score { get; set; }

        /// <summary>
        /// Gets or sets the log probability over the full vocabulary, summed along a sequence for its score.
        /// </summary>
        public float LogProbability { get; set; }
    }


    /// <summary>
    /// The TopK token indices (I) and their logits (V), highest first.
    /// </summary>
    /// <param name="I">The token indices [1, k].</param>
    /// <param name="V">The logits [1, k].</param>
    public record TopkResult(Tensor<long> I, Tensor<float> V);
}
