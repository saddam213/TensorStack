using System;
using System.Globalization;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.HuggingFace.Native
{
    internal static class ProgressParser
    {
        /// <summary>
        /// Parses a pipeline notification.
        /// </summary>
        /// <param name="inputData">The input data.</param>
        /// <param name="tensor">The tensor.</param>
        /// <returns>PipelineProgress, or null if invalid.</returns>
        internal static PipelineProgress ParseNotification(string inputData, Tensor<float> tensor)
        {
            if (string.IsNullOrWhiteSpace(inputData))
                return null;

            // {Key}|{Subkey}|{elapsedkey}|{Timestamp}|{Elapsed}|{Value}|{Maximum}|{BatchValue}|{BatchMaximum}|{Message}
            var parameters = inputData.Split('|', 10);
            if (parameters.Length < 10)
                return null;

            return new PipelineProgress
            {
                Key = parameters[0],
                Subkey = parameters[1],
                ElapsedKey = parameters[2],
                Timestamp = DateTime.Parse(parameters[3], CultureInfo.InvariantCulture),
                Elapsed = float.Parse(parameters[4], CultureInfo.InvariantCulture),
                Value = int.Parse(parameters[5], CultureInfo.InvariantCulture),
                Maximum = int.Parse(parameters[6], CultureInfo.InvariantCulture),
                BatchValue = int.Parse(parameters[7], CultureInfo.InvariantCulture),
                BatchMaximum = int.Parse(parameters[8], CultureInfo.InvariantCulture),
                Message = parameters[9],
                Tensors = tensor == null ? null : [tensor]
            };
        }


        /// <summary>
        /// Parses a generated token.
        /// </summary>
        /// <param name="inputData">The input data.</param>
        /// <returns>PipelineProgress, or null if invalid.</returns>
        internal static PipelineProgress ParseToken(string inputData)
        {
            if (string.IsNullOrWhiteSpace(inputData))
                return null;

            // {TokenCount}|{Elapsed}|{Token}
            var parameters = inputData.Split('|', 3);
            if (parameters.Length != 3)
                return null;

            return new PipelineProgress
            {
                Key = "Generate",
                Subkey = "Token",
                ElapsedKey = "Token",
                Message = parameters[2],
                Value = int.Parse(parameters[0], CultureInfo.InvariantCulture),
                Elapsed = float.Parse(parameters[1], CultureInfo.InvariantCulture) * 1000,
                Timestamp = DateTime.UtcNow
            };
        }
    }
}
