using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.FastFlowLM.Native;
using TensorStack.LLM;
using TensorStack.LLM.Common;

namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// Creates the request the FastFlowLM library renders a prompt from.
    /// </summary>
    internal static class ChatRequest
    {
        /// <summary>
        /// Creates the request as JSON, its images and audio go into buffers the request refers to by index.
        /// </summary>
        /// <param name="options">The text options.</param>
        /// <param name="messages">The messages, special tokens removed from their content.</param>
        /// <param name="isVisionSupported">Whether the model takes image input.</param>
        /// <param name="isAudioSupported">Whether the model takes audio input.</param>
        /// <param name="media">The buffers that receive the images and audio of the messages.</param>
        public static string Create(GenerateTextOptions options, IReadOnlyList<ConversationMessage> messages, bool isVisionSupported, bool isAudioSupported, MediaBuffers media)
        {
            var toolCalls = new PromptToolCalls();
            var inputs = new MediaInputs(options, media);
            var items = new JsonArray();
            foreach (var message in messages)
            {
                items.Add(message.Role switch
                {
                    ConversationRole.System => new JsonObject { ["role"] = "system", ["content"] = message.Content ?? string.Empty },
                    ConversationRole.Assistant => ToJson(PromptFormatter.CreateAssistantMessage(message, toolCalls)),
                    ConversationRole.Tool => ToJson(toolCalls.CreateResult(message.Content)),
                    _ => CreateUserMessage(inputs, message, isVisionSupported, isAudioSupported)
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
        /// Creates a user message with its images and audio as indexes of media buffers.
        /// </summary>
        /// <param name="inputs">The images and audio of the request.</param>
        /// <param name="message">The message.</param>
        /// <param name="isVisionSupported">Whether the model takes image input.</param>
        /// <param name="isAudioSupported">Whether the model takes audio input.</param>
        private static JsonObject CreateUserMessage(MediaInputs inputs, ConversationMessage message, bool isVisionSupported, bool isAudioSupported)
        {
            var result = new JsonObject { ["role"] = "user", ["content"] = message.Content ?? string.Empty };
            if (message.ImageIndex is { Length: > 0 })
            {
                if (!isVisionSupported)
                    throw new NotSupportedException("The model does not support image input.");

                result["images"] = new JsonArray([.. message.ImageIndex.Select(x => (JsonNode)inputs.GetImage(x))]);
            }
            if (message.AudioIndex is { Length: > 0 })
            {
                if (!isAudioSupported)
                    throw new NotSupportedException("The model does not support audio input.");

                result["audios"] = new JsonArray([.. message.AudioIndex.Select(x => (JsonNode)inputs.GetAudio(x))]);
            }
            return result;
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


        /// <summary>
        /// The images and audio of the options as media buffers, each added once however many messages refer to it.
        /// </summary>
        private sealed class MediaInputs
        {
            private readonly GenerateTextOptions _options;
            private readonly MediaBuffers _media;
            private readonly Dictionary<int, int> _images = new Dictionary<int, int>();
            private readonly Dictionary<int, int> _audios = new Dictionary<int, int>();

            /// <summary>
            /// Initializes a new instance of the <see cref="MediaInputs"/> class.
            /// </summary>
            /// <param name="options">The text options.</param>
            /// <param name="media">The buffers that receive the images and audio.</param>
            public MediaInputs(GenerateTextOptions options, MediaBuffers media)
            {
                _options = options;
                _media = media;
            }


            /// <summary>
            /// Gets the buffer index of an input image.
            /// </summary>
            /// <param name="index">The index of the image in the options.</param>
            public int GetImage(int index)
            {
                if (!_images.TryGetValue(index, out var buffer))
                    _images[index] = buffer = _media.AddImage(GetInput(_options.InputImages, index, "image"));

                return buffer;
            }


            /// <summary>
            /// Gets the buffer index of an input audio clip.
            /// </summary>
            /// <param name="index">The index of the audio in the options.</param>
            public int GetAudio(int index)
            {
                if (!_audios.TryGetValue(index, out var buffer))
                    _audios[index] = buffer = _media.AddAudio(GetInput(_options.InputAudios, index, "audio"));

                return buffer;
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
        }
    }
}
