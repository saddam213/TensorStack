# TensorStack.FastFlowLM
Basic .NET Wrapper API for [FastFlowLM](https://github.com/ROCm/FastFlowLM)

Runs language and speech recognition models on AMD Ryzen AI (XDNA2) NPUs with streaming, thinking, tool calls and image/audio input. Requires NPU driver 32.0.203.311 or newer.
The options, messages and tools are in [TensorStack.LLM](../TensorStack.LLM/README.md), shared with the other language model backends.

Powered by FastFlowLM. Its NPU kernels and prebuilt engines are under the FastFlowLM binary licence, which is installed with the runtime.


## Chat Example
Generate text using Qwen 3.5, the text is reported to the progress callback as it is generated
```csharp
using (var backend = new FastFlowLMBackend(VendorType.AMD))
{
    await backend.InitializeAsync();

    var progress = new Progress<PipelineProgress>(x => Console.Write(x.Message));
    using (var pipeline = new FastFlowLMPipeline(backend, progress))
    {
        await pipeline.LoadAsync(new FastFlowLMOptions
        {
            ModelPath = "models/Qwen3.5-4B-NPU2",
            Template = PromptTemplate.Qwen35
        });

        TextInput result = await pipeline.GenerateTextAsync(new GenerateTextOptions
        {
            Conversation =
            [
                new ConversationMessage(ConversationRole.System, "You are a helpful assistant."),
                new ConversationMessage(ConversationRole.User, "What is an NPU?")
            ]
        });
    }
}
```

## Tool Call Example
A tool is a class with a name, a description, its parameters and the code to run. `GenerateTextAsync` with tools runs the ones the model calls and generates again until it answers. `DateTimeTool` is included
```csharp
using (var backend = new FastFlowLMBackend(VendorType.AMD))
{
    await backend.InitializeAsync();

    using (var pipeline = new FastFlowLMPipeline(backend))
    {
        await pipeline.LoadAsync(new FastFlowLMOptions
        {
            ModelPath = "models/Qwen3.5-4B-NPU2",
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

## Transcribe Example
A speech recognition model (Whisper) is loaded the same way and transcribes with `TranscribeAsync`, `IsTranscriptionModel` tells the two kinds apart. Use `GenerateTextStreamAsync` for live audio, a microphone for example
```csharp
using (var pipeline = new FastFlowLMPipeline(backend))
{
    await pipeline.LoadAsync(new FastFlowLMOptions
    {
        ModelPath = "models/Whisper-V3-Turbo-NPU2"
    });

    TextInput result = await pipeline.TranscribeAsync(new TranscribeOptions
    {
        InputAudio = audioTensor
    });
}
```

## Models
The model folder must be named as FastFlowLM names the model (the `name` in its `model_list.json`, e.g. `Qwen3.5-4B-NPU2`) and hold the files that list gives for it. The folder can be in any directory. The engine reads paths in the code page of the process: for folders with other characters in their names give the application a manifest with `activeCodePage` set to `UTF-8`, as Amuse.Host.FastFlowLM has.

## Native Library
The package includes `flmapi.dll`, a C interface over the FastFlowLM engine. It only works with the FastFlowLM version it was built against, the source is in [saddam213/Providers](https://github.com/saddam213/Providers/tree/master/FastFlowLM)
