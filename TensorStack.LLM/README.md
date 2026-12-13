# TensorStack.LLM
Shared language model classes for the TensorStack backends

## Nuget Package
[![LLM Badge](https://img.shields.io/nuget/v/TensorStack.LLM?color=4bc51e&label=TensorStack.LLM)](https://www.nuget.org/packages/TensorStack.LLM)

Everything about running a language model that does not depend on the runtime underneath. [TensorStack.LlamaCpp](../TensorStack.LlamaCpp/README.md) and [TensorStack.FastFlowLM](../TensorStack.FastFlowLM/README.md) are built on it, so a conversation, its options, its tools and the text that comes back are the same on both.

| Namespace | Contents |
|-----------|----------|
| `TensorStack.LLM` | `PromptTemplate`, `ConversationRole`, `LogLevelType` |
| `TensorStack.LLM.Common` | `GenerateTextOptions` and `ConversationMessage`; `PromptFormatter` and `ChatTemplate`, which render a conversation with the chat template of a model family; `TokenVocabulary`, `ResponseParser`, `ResponseWriter` and `ToolCallNormalizer`, which turn generated tokens into text with thinking as `<think>...</think>` and each tool call as one JSON object inside `<tool_call>...</tool_call>`; `ContextTiers`, the sizes of a context that grows as it fills |
| `TensorStack.LLM.Models` | A formatter and the chat template for each model family: Qwen 3.x, Qwen 4, Gemma 4, Granite 4.2, Nemotron 3.5, LFM3, gpt-oss, Muse Glimmer, Inkling 2, Mistral Small 4 |
| `TensorStack.LLM.Tools` | `ToolBase` to write a tool, `ToolPipeline` to run the loop of tool calls and answers over any generation |

A backend supplies the tokenizer by deriving from `TokenVocabulary`, samples and evaluates tokens, and hands each token to a `ResponseWriter`.