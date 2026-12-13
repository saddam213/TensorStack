# TensorStack.LlamaCpp
Basic .NET Wrapper API for [llama.cpp](https://github.com/ggml-org/llama.cpp)

## Nuget Package
[![LlamaCpp Badge](https://img.shields.io/nuget/v/TensorStack.LlamaCpp?color=4bc51e&label=TensorStack.LlamaCpp)](https://www.nuget.org/packages/TensorStack.LlamaCpp)

Runs GGUF language models (Qwen 3.x, Qwen 4, Gemma 4, Granite 4.2, Nemotron 3.5, LFM3, gpt-oss, Muse Glimmer, Inkling 2, Mistral Small 4) with streaming, thinking, tool calls and image/audio input.
Thinking and tool calls are returned in the same normalized form for every model: `<think>...</think>` and `<tool_call>...</tool_call>`. A tool call is always one JSON object, `{"name":"...","arguments":{...}}`, whatever notation the model writes; it is held back until it is complete and then returned in one piece.
The options, messages, prompt templates and tools are in [TensorStack.LLM](../TensorStack.LLM/README.md) (`TensorStack.LLM`, `TensorStack.LLM.Common`, `TensorStack.LLM.Tools`), shared with the other language model backends.


## Chat Example
Generate text using Qwen 3.5, tokens are reported to the progress callback as they are generated
```csharp
using (var backend = new LlamaCppBackend(VendorType.Nvidia))
{
    await backend.InitializeAsync();

    var progress = new Progress<PipelineProgress>(x => Console.Write(x.Message));
    using (var pipeline = new LlamaCppPipeline(backend, progress))
    {
        await pipeline.LoadAsync(new LlamaCppOptions
        {
            ModelPath = "models/Qwen3.5-9B-GGUF/Qwen3.5-9B-Q8_0.gguf",
            Template = PromptTemplate.Qwen35
        });

        TextInput result = await pipeline.GenerateTextAsync(new GenerateTextOptions
        {
            IsThinkingEnabled = true,
            Conversation =
            [
                new ConversationMessage(ConversationRole.System, "You are a helpful assistant."),
                new ConversationMessage(ConversationRole.User, "What is the capital of France?")
            ]
        });
    }
}
```


## Tool Call Example
A tool is a class with a name, a description, its parameters and the code to run. `GenerateTextAsync` with tools gives the tools to the model, runs the ones it calls and generates again until it answers. `DateTimeTool` is included
```csharp
using (var backend = new LlamaCppBackend(VendorType.Nvidia))
{
    await backend.InitializeAsync();

    using (var pipeline = new LlamaCppPipeline(backend))
    {
        await pipeline.LoadAsync(new LlamaCppOptions
        {
            ModelPath = "models/Qwen3.5-9B-GGUF/Qwen3.5-9B-Q8_0.gguf",
            Template = PromptTemplate.Qwen35
        });

        var options = new GenerateTextOptions
        {
            Conversation = [new ConversationMessage(ConversationRole.User, "What day is it, and what is 12.5 multiplied by 34?")]
        };
        TextInput result = await pipeline.GenerateTextAsync(options, [new DateTimeTool(), new MultiplyTool()]);
        Console.WriteLine(result.Text);
    }
}

public sealed class MultiplyTool : ToolBase
{
    public override string Name => "multiply";
    public override string Description => "Multiply two numbers.";
    public override IReadOnlyList<ToolParameter> Parameters =>
    [
        new ToolParameter("a", ToolParameterType.Number, "The first number.", true),
        new ToolParameter("b", ToolParameterType.Number, "The second number.", true)
    ];

    public override Task<string> ExecuteAsync(ToolCall call, CancellationToken cancellationToken = default)
    {
        var result = call.GetArgument<double>("a") * call.GetArgument<double>("b");
        return Task.FromResult(SuccessResult(result));
    }
}
```
Whatever a tool needs to run (settings, services) goes to its constructor. The tool calls and their results are added to `options.Conversation`, and an exception in a tool is given to the model as the error of the call. Files a tool adds to `call.OutputFiles` are returned in `result.OutputFiles`.

To run the loop over your own generation, for example a pipeline in another process, use `ToolPipeline.RunAsync` with a delegate that adds `request.Messages` to the conversation and generates with `request.Tools`. Without the tool classes, `GenerateTextOptions.Tools` takes OpenAI style function schemas, the result then contains `<tool_call>` blocks with the calls as JSON.


## Vision Example
Describe an image using Gemma 4, image and audio input needs the multimodal projector (mmproj) of the model
```csharp
using (var backend = new LlamaCppBackend(VendorType.Nvidia))
{
    await backend.InitializeAsync();

    using (var pipeline = new LlamaCppPipeline(backend))
    {
        await pipeline.LoadAsync(new LlamaCppOptions
        {
            ModelPath = "models/Gemma-4-E4B-IT-GGUF/gemma-4-E4B-it-Q8_0.gguf",
            ProjectorPath = "models/Gemma-4-E4B-IT-GGUF/mmproj-gemma-4-E4B-it-Q8_0.gguf",
            Template = PromptTemplate.Gemma4
        });

        TextInput result = await pipeline.GenerateTextAsync(new GenerateTextOptions
        {
            InputImages = [image],
            Conversation = [new ConversationMessage(ConversationRole.User, "Describe this image.", ImageIndex: [0])]
        });
    }
}
```


## Options
`LlamaCppOptions` are set when the model is loaded.

| Option | Description |
|---|---|
| `Template` | The prompt format of the model family: `Qwen30`, `Qwen35`, `Qwen36`, `Qwen38`, `Qwen4`, `Gemma4`, `Granite42`, `Nemotron35`, `LFM3`, `GptOss`, `MuseGlimmer`, `Inkling2`, `Mistral4` |
| `ProjectorPath` | The multimodal projector (mmproj GGUF), required for image and audio input |
| `Device` / `DeviceName` | The GPU to use, by index or by name |
| `GpuLayers` | Layers to offload to the GPU, `-1` for all, `0` for CPU only |
| `ContextSize` | The maximum context size in tokens, the conversation and the generated text must fit in it, `0` uses the context size the model was trained with |
| `InitialContextSize` | The context size that is allocated when the model is loaded, `4096` by default, `0` allocates the whole `ContextSize` |
| `ContextGrowthSize` | The tokens added to the context each time the conversation needs more, `4096` by default, `0` extends straight to `ContextSize` |
| `CacheType` | The key/value cache storage type, `Q8_0` and `Q4_0` use less memory and need flash attention |

The prompt is rendered by the chat template of the model family, the Jinja files in the `Models` folder of each family that are built into the library.

The context starts at `InitialContextSize` and grows by `ContextGrowthSize` when the conversation needs more, up to `ContextSize`, so a short conversation does not hold the memory of a long one. The evaluated conversation is moved to the larger context, it is not evaluated again. When the larger context does not fit the GPU its key/value cache moves to system memory, and a new conversation starts at the smallest size that fits it again.

The conversation is cached between calls, so a follow up message only evaluates the new part of the conversation.
Models with recurrent state (Qwen 3.5 and later) can not rewind their cache and evaluate the whole conversation each call.
