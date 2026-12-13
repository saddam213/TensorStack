using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using TensorStack.Common.Audio;
using TensorStack.Common.Jinja;
using TensorStack.LLM;
using TensorStack.LLM.Common;
using TensorStack.Media.Image;

namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// Creates the request the FastFlowLM library renders a prompt from.
    /// </summary>
    internal static class ChatRequest
    {
        /// <summary>
        /// Creates the request as JSON.
        /// </summary>
        /// <param name="options">The text options.</param>
        /// <param name="messages">The messages, special tokens removed from their content.</param>
        /// <param name="isVisionSupported">Whether the model takes image input.</param>
        /// <param name="isAudioSupported">Whether the model takes audio input.</param>
        public static string Create(GenerateTextOptions options, IReadOnlyList<ConversationMessage> messages, bool isVisionSupported, bool isAudioSupported)
        {
            var toolCalls = new PromptToolCalls();
            var items = new JsonArray();
            foreach (var message in messages)
            {
                items.Add(message.Role switch
                {
                    ConversationRole.System => new JsonObject { ["role"] = "system", ["content"] = message.Content ?? string.Empty },
                    ConversationRole.Assistant => ToJson(PromptFormatter.CreateAssistantMessage(message, toolCalls)),
                    ConversationRole.Tool => ToJson(toolCalls.CreateResult(message.Content)),
                    _ => CreateUserMessage(options, message, isVisionSupported, isAudioSupported)
                });
            }

            var request = new JsonObject
            {
                ["messages"] = items,
                ["thinking"] = options.IsThinkingEnabled,
                ["sampler"] = new JsonObject
                {
                    ["temperature"] = options.IsSamplingEnabled ? options.Temperature : 0f,
                    ["top_k"] = options.TopK,
                    ["top_p"] = options.TopP > 0 ? options.TopP : 1f,
                    ["min_p"] = options.MinP,
                    ["seed"] = options.Seed
                }
            };

            var tools = PromptFormatter.CreateTools(options.Tools, true);
            if (!tools.IsNone)
                request["tools"] = ToJson(tools);

            return request.ToJsonString();
        }


        /// <summary>
        /// Creates a user message with its images as PNG files and its audio as WAV files, base64 encoded.
        /// </summary>
        /// <param name="options">The text options.</param>
        /// <param name="message">The message.</param>
        /// <param name="isVisionSupported">Whether the model takes image input.</param>
        /// <param name="isAudioSupported">Whether the model takes audio input.</param>
        private static JsonObject CreateUserMessage(GenerateTextOptions options, ConversationMessage message, bool isVisionSupported, bool isAudioSupported)
        {
            var result = new JsonObject { ["role"] = "user", ["content"] = message.Content ?? string.Empty };
            if (message.ImageIndex is { Length: > 0 })
            {
                if (!isVisionSupported)
                    throw new NotSupportedException("The model does not support image input.");

                result["images"] = new JsonArray([.. message.ImageIndex.Select(x => (JsonNode)EncodeImage(GetInput(options.InputImages, x, "image")))]);
            }
            if (message.AudioIndex is { Length: > 0 })
            {
                if (!isAudioSupported)
                    throw new NotSupportedException("The model does not support audio input.");

                result["audios"] = new JsonArray([.. message.AudioIndex.Select(x => (JsonNode)Convert.ToBase64String(WaveEncoder.Encode(GetInput(options.InputAudios, x, "audio"))))]);
            }
            return result;
        }


        /// <summary>
        /// Encodes an image as a base64 PNG file.
        /// </summary>
        /// <param name="imageTensor">The image.</param>
        private static string EncodeImage(TensorStack.Common.Tensor.ImageTensor imageTensor)
        {
            using (var input = new ImageInput(imageTensor))
            using (var image = SKImage.FromBitmap(input.Image))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
            {
                return Convert.ToBase64String(data.ToArray());
            }
        }


        /// <summary>
        /// Gets the input a conversation message refers to.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="index">The index.</param>
        /// <param name="name">The input name.</param>
        private static T GetInput<T>(List<T> inputs, int index, string name)
        {
            if (inputs == null || index < 0 || index >= inputs.Count)
                throw new ArgumentOutOfRangeException(nameof(index), $"The conversation refers to input {name} {index} which was not provided.");

            return inputs[index];
        }


        /// <summary>
        /// Converts a value of a chat template context to JSON.
        /// </summary>
        /// <param name="value">The value.</param>
        private static JsonNode ToJson(JinjaValue value)
        {
            return value.Kind switch
            {
                JinjaValueKind.String => JsonValue.Create(value.String),
                JinjaValueKind.Boolean => JsonValue.Create(value.Boolean),
                JinjaValueKind.Integer => JsonValue.Create(value.Integer),
                JinjaValueKind.Float => JsonValue.Create(value.Float),
                JinjaValueKind.List or JinjaValueKind.Tuple => new JsonArray([.. value.Items.Select(ToJson)]),
                JinjaValueKind.Dictionary => new JsonObject(value.Entries.Select(x => KeyValuePair.Create(x.Key, ToJson(x.Value)))),
                _ => null
            };
        }
    }
}
