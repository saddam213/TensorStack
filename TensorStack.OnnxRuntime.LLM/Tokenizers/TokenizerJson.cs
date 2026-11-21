// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public sealed class TokenizerJson
    {
        public const string FileName = "tokenizer.json";
        public string ModelType { get; private set; }
        public bool ByteFallback { get; private set; }
        public string UnknownToken { get; private set; }
        public Dictionary<string, long> Vocabulary { get; } = new Dictionary<string, long>(StringComparer.Ordinal);
        public List<(string PartA, string PartB)> Merges { get; } = new List<(string, string)>();
        public Dictionary<long, string> AddedTokens { get; } = new Dictionary<long, string>();


        /// <summary>
        /// Gets the tokenizer.json path in the specified folder.
        /// </summary>
        /// <param name="folder">The folder.</param>
        public static string GetPath(string folder)
        {
            return Path.Combine(folder, FileName);
        }


        /// <summary>
        /// Loads the tokenizer.json in the specified folder.
        /// </summary>
        /// <param name="folder">The folder.</param>
        /// <returns>The tokenizer.json, or null when the folder has none.</returns>
        public static TokenizerJson Load(string folder)
        {
            var path = GetPath(folder);
            if (!File.Exists(path))
                return null;

            using (var stream = File.OpenRead(path))
            using (var document = JsonDocument.Parse(stream))
            {
                var root = document.RootElement;
                var tokenizerJson = new TokenizerJson();
                if (root.TryGetProperty("model", out var model))
                {
                    tokenizerJson.ModelType = GetString(model, "type");
                    tokenizerJson.UnknownToken = GetString(model, "unk_token");
                    tokenizerJson.ByteFallback = model.TryGetProperty("byte_fallback", out var byteFallback) && byteFallback.ValueKind == JsonValueKind.True;

                    if (model.TryGetProperty("vocab", out var vocab) && vocab.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var entry in vocab.EnumerateObject())
                            tokenizerJson.Vocabulary.TryAdd(entry.Name, entry.Value.GetInt64());
                    }

                    if (model.TryGetProperty("merges", out var merges) && merges.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var merge in merges.EnumerateArray())
                        {
                            if (merge.ValueKind == JsonValueKind.Array && merge.GetArrayLength() == 2)
                            {
                                tokenizerJson.Merges.Add((merge[0].GetString(), merge[1].GetString()));
                                continue;
                            }

                            var parts = merge.GetString()?.Split(' ', 2);
                            if (parts?.Length == 2)
                                tokenizerJson.Merges.Add((parts[0], parts[1]));
                        }
                    }
                }

                if (root.TryGetProperty("added_tokens", out var addedTokens) && addedTokens.ValueKind == JsonValueKind.Array)
                {
                    foreach (var addedToken in addedTokens.EnumerateArray())
                        tokenizerJson.AddedTokens.TryAdd(addedToken.GetProperty("id").GetInt64(), addedToken.GetProperty("content").GetString());
                }
                return tokenizerJson;
            }
        }


        /// <summary>
        /// Gets a string property, null when missing or not a string.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="name">The property name.</param>
        private static string GetString(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
    }
}
