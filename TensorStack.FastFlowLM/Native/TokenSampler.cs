using System;
using System.Collections.Generic;
using TensorStack.LLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// Samples the next token from a row of logits, the same steps in the same order as the llama.cpp sampler chain.
    /// </summary>
    internal sealed unsafe class TokenSampler
    {
        private const int MaxCandidates = 1024;
        private readonly Random _random;
        private readonly bool _isGreedy;
        private readonly int _topK;
        private readonly float _typicalP;
        private readonly float _topP;
        private readonly float _minP;
        private readonly float _temperature;
        private readonly float _repetitionPenalty;
        private readonly float _presencePenalty;
        private readonly int _penaltyRange;
        private readonly Queue<int> _penaltyTokens = new Queue<int>();
        private readonly Dictionary<int, int> _penaltyCounts = [];
        private readonly int[] _candidateTokens;
        private readonly float[] _candidateLogits;
        private readonly double[] _probabilities;
        private readonly double[] _scores;
        private readonly int[] _order;
        private float[] _logits = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="TokenSampler"/> class.
        /// </summary>
        /// <param name="options">The options.</param>
        public TokenSampler(GenerateTextOptions options)
        {
            _isGreedy = !options.IsSamplingEnabled || options.Temperature <= 0;
            _topK = options.TopK > 0 ? Math.Min(options.TopK, MaxCandidates) : MaxCandidates;
            _typicalP = options.TypicalP;
            _topP = options.TopP;
            _minP = options.MinP;
            _temperature = options.Temperature;
            _repetitionPenalty = options.RepetitionPenalty > 0 ? options.RepetitionPenalty : 1f;
            _presencePenalty = options.PresencePenalty;
            _penaltyRange = _repetitionPenalty != 1f || _presencePenalty != 0f ? options.RepetitionPenaltyRange : 0;
            _random = options.Seed > 0 ? new Random(options.Seed) : new Random();
            _candidateTokens = new int[_topK];
            _candidateLogits = new float[_topK];
            _probabilities = new double[_topK];
            _scores = new double[_topK];
            _order = new int[_topK];
        }


        /// <summary>
        /// Samples a token and accepts it into the penalty window.
        /// </summary>
        /// <param name="logits">The bf16 logits of the last step.</param>
        /// <param name="count">The number of logits.</param>
        public int Sample(ushort* logits, int count)
        {
            if (_logits.Length != count)
                _logits = new float[count];

            // bfloat16 is the upper half of a float
            var values = _logits;
            for (int i = 0; i < count; i++)
            {
                values[i] = BitConverter.Int32BitsToSingle(logits[i] << 16);
            }

            ApplyPenalties(values);
            return Accept(_isGreedy ? GetGreedy(values) : GetSampled(values));
        }


        /// <summary>
        /// Applies the repetition and presence penalty to the tokens in the penalty window.
        /// </summary>
        /// <param name="logits">The logits.</param>
        private void ApplyPenalties(float[] logits)
        {
            if (_penaltyCounts.Count == 0)
                return;

            foreach (var token in _penaltyCounts.Keys)
            {
                if (token < 0 || token >= logits.Length)
                    continue;

                var logit = logits[token];
                logit = logit <= 0 ? logit * _repetitionPenalty : logit / _repetitionPenalty;
                logits[token] = logit - _presencePenalty;
            }
        }


        /// <summary>
        /// Gets the token with the highest logit.
        /// </summary>
        /// <param name="logits">The logits.</param>
        private static int GetGreedy(float[] logits)
        {
            var token = 0;
            var maximum = float.NegativeInfinity;
            for (int i = 0; i < logits.Length; i++)
            {
                if (logits[i] > maximum)
                {
                    maximum = logits[i];
                    token = i;
                }
            }
            return token;
        }


        /// <summary>
        /// Draws a token from the candidates left by top k, typical p, top p and min p at the temperature.
        /// </summary>
        /// <param name="logits">The logits.</param>
        private int GetSampled(float[] logits)
        {
            // Top k, kept sorted high to low
            var count = 0;
            for (int i = 0; i < logits.Length; i++)
            {
                var value = logits[i];
                if (float.IsNaN(value) || (count == _topK && value <= _candidateLogits[count - 1]))
                    continue;

                var position = count < _topK ? count++ : count - 1;
                while (position > 0 && _candidateLogits[position - 1] < value)
                {
                    _candidateLogits[position] = _candidateLogits[position - 1];
                    _candidateTokens[position] = _candidateTokens[position - 1];
                    position--;
                }
                _candidateLogits[position] = value;
                _candidateTokens[position] = i;
            }

            if (count == 0)
                return GetGreedy(logits);

            // Typical p, top p and min p work on the probabilities before the temperature
            if (_typicalP > 0 && _typicalP < 1f)
                count = KeepTypical(count);

            ComputeProbabilities(count, 1f);
            if (_topP > 0 && _topP < 1f)
            {
                var kept = 0;
                var mass = 0.0;
                while (kept < count)
                {
                    mass += _probabilities[kept++];
                    if (mass >= _topP)
                        break;
                }
                count = kept;
            }

            if (_minP > 0)
            {
                var threshold = _probabilities[0] * _minP;
                var kept = 1;
                while (kept < count && _probabilities[kept] >= threshold)
                    kept++;
                count = kept;
            }

            // Temperature and draw
            ComputeProbabilities(count, _temperature);
            var target = _random.NextDouble();
            var running = 0.0;
            for (int i = 0; i < count; i++)
            {
                running += _probabilities[i];
                if (target <= running)
                    return _candidateTokens[i];
            }
            return _candidateTokens[count - 1];
        }


        /// <summary>
        /// Keeps the candidates whose information is closest to the entropy of the distribution, up to the typical probability mass.
        /// </summary>
        /// <param name="count">The number of candidates.</param>
        /// <returns>The number of candidates kept, still sorted high to low.</returns>
        private int KeepTypical(int count)
        {
            ComputeProbabilities(count, 1f);
            var entropy = 0.0;
            for (int i = 0; i < count; i++)
            {
                if (_probabilities[i] > 0)
                    entropy -= _probabilities[i] * Math.Log(_probabilities[i]);
            }

            for (int i = 0; i < count; i++)
            {
                _scores[i] = Math.Abs(-Math.Log(_probabilities[i]) - entropy);
                _order[i] = i;
            }
            Array.Sort(_scores, _order, 0, count);

            var kept = 0;
            var mass = 0.0;
            while (kept < count)
            {
                mass += _probabilities[_order[kept++]];
                if (mass > _typicalP)
                    break;
            }

            // Back in candidate order, each kept candidate moves to an earlier or the same place
            Array.Sort(_order, 0, kept);
            for (int i = 0; i < kept; i++)
            {
                _candidateLogits[i] = _candidateLogits[_order[i]];
                _candidateTokens[i] = _candidateTokens[_order[i]];
            }
            return kept;
        }


        /// <summary>
        /// Converts the first candidates to probabilities at a temperature.
        /// </summary>
        /// <param name="count">The number of candidates.</param>
        /// <param name="temperature">The temperature.</param>
        private void ComputeProbabilities(int count, float temperature)
        {
            var maximum = _candidateLogits[0];
            var sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                _probabilities[i] = Math.Exp((_candidateLogits[i] - maximum) / temperature);
                sum += _probabilities[i];
            }
            for (int i = 0; i < count; i++)
            {
                _probabilities[i] /= sum;
            }
        }


        /// <summary>
        /// Adds a generated token to the penalty window.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <returns>The token.</returns>
        public int Accept(int token)
        {
            if (_penaltyRange == 0)
                return token;

            _penaltyTokens.Enqueue(token);
            _penaltyCounts[token] = _penaltyCounts.GetValueOrDefault(token) + 1;
            if (_penaltyRange > 0 && _penaltyTokens.Count > _penaltyRange)
            {
                var removed = _penaltyTokens.Dequeue();
                if (--_penaltyCounts[removed] == 0)
                    _penaltyCounts.Remove(removed);
            }
            return token;
        }
    }
}
