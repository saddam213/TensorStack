# TensorStack.FastFlowLM
Basic .NET Wrapper API for [FastFlowLM](https://github.com/ROCm/FastFlowLM), language models on AMD Ryzen AI (XDNA2) NPUs

Powered by FastFlowLM. The FastFlowLM runtime is MIT licensed, its NPU kernels and prebuilt engines are distributed unmodified under the FastFlowLM binary licence, which is installed with the runtime.

Runs FastFlowLM q4nx language and speech recognition models with streaming, thinking, tool calls and image and audio input. A model is loaded in the process through `flmapi`, a C interface over the FastFlowLM engine that is included in this package.
FastFlowLM renders the prompt with the chat template of the model, prepares its images and audio and keeps the conversation between calls. The response is generated token by token on this side, with the sampler, the output parsing and the tool call handling of [TensorStack.LLM](../TensorStack.LLM/README.md), the same as TensorStack.LlamaCpp uses; `FastFlowLMOptions.Template` selects the family, so the model families are the ones TensorStack.LLM has a template for.
The context grows as it fills, from `InitialContextSize` in steps of `ContextGrowthSize` up to `ContextSize`. An engine that can grow in place does, for the others the conversation is saved, the engine is built again larger and the conversation is loaded into it.
Thinking and tool calls are returned in the same normalized form as TensorStack.LlamaCpp: `<think>...</think>` and `<tool_call>...</tool_call>`. A tool call is always one JSON object, `{"name":"...","arguments":{...}}`.
Speech recognition models (Whisper, Confucius R2T2) transcribe audio that is still arriving, a microphone for example, with `GenerateTextStreamAsync`: the audio since the last pause is transcribed again about once a second and each word is returned once two passes agree on it, so the text that is returned never changes. They transcribe a clip with `TranscribeAsync`; a model that reports its text in pieces does so as it works through the audio when `TranscribeOptions.ChunkDuration` is set.

Requires an XDNA2 NPU and NPU driver 32.0.203.311 or newer.

Installing the backend downloads the official FastFlowLM release and adds `flmapi.dll` from this package to it. `flmapi.dll` only works with the FastFlowLM version it was built against, 1.0.16. To use another version, build `flmapi.dll` for it from the [source](https://github.com/saddam213/Providers/tree/master/FastFlowLM) and add it to the zip in `BackendConfig.Requirements`: a library that comes with the runtime is used instead of the one in this package.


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

## Transcribe Example
A speech recognition model (Whisper) is loaded the same way and transcribes with `TranscribeAsync`, `IsTranscriptionModel` tells the two kinds apart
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
