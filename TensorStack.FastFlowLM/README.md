# TensorStack.FastFlowLM
Basic .NET Wrapper API for [FastFlowLM](https://github.com/ROCm/FastFlowLM)

Runs language and speech recognition models on AMD Ryzen AI (XDNA2) NPUs with streaming, thinking, tool calls and image/audio input, and generates images, music and video. Requires NPU driver 32.0.203.311 or newer.
The options, messages and tools are in [TensorStack.LLM](../TensorStack.LLM/README.md), shared with the other language model backends.

Powered by FastFlowLM. Its NPU kernels and prebuilt engines are under the FastFlowLM binary licence, which is installed with the runtime.
Image, music and video generation is powered by [OpenFlowLM-Next](https://github.com/Atomic-Germ/OpenFlowLM-Next), its engine and NPU kernels are under the MIT licence.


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

## Image Example
An image model is loaded the same way and generates with `GenerateImageAsync`, `IsImageModel` tells it apart. The denoising steps run on the NPU, the text encoder and VAE on the NPU or the CPU depending on the model. `ImageSizes` are the square sizes the model generates at (512 and 1024 for FLUX.2 klein 4B), the stages and steps are reported to the progress callback. Set `InputImages` to edit from reference images, each is cropped and resized to the output size
```csharp
using (var pipeline = new FastFlowLMPipeline(backend, progress))
{
    await pipeline.LoadAsync(new FastFlowLMOptions
    {
        ModelPath = "models/FLUX.2-klein-4B-NPU2"
    });

    ImageTensor result = await pipeline.GenerateImageAsync(new GenerateImageOptions
    {
        Prompt = "A red fox in fresh snow, detailed fur, morning light",
        Width = 1024,
        Height = 1024,
        Seed = 42
    });
}
```
`GuidanceScale` (0 for the model's own, up to 1 for none) with a `NegativePrompt`, `Sampler` and `Scheduler` (those of StableDiffusion.cpp, see `SamplerType` and `SchedulerType`) work for images, songs and videos. `StartImage` with a `Strength` makes an image to image, and with a `MaskImage` (white is repainted) an inpaint or outpaint. An edit model takes `InputImages` with them: the edit starts from the start image and the mask keeps it. `Loras` are merged into the weights when the selection changes. `DiffusionSamplingSupport` says what the loaded model takes: models distilled to fixed steps (MiniMax-H3, the video models) take the samplers of one evaluation a step and no scheduler. The default request stays on the NPU; any of these updates the latents of each step on the CPU, and guidance runs every step twice.

FLUX.2 klein 4B holds its weights and the buffers of one size at a time in system memory: 10 GB at 512 and 14 GB at 1024, 11 GB and 18 GB for edits. Other sizes run in token buckets: any multiple of `ImageSizeStep` from `ImageMinSize` a side up to `ImageMaxPixels`. A klein edit takes references while the output's tokens (16 x 16 pixels) times one plus the references fit 32768: seven at 1024 x 1024, three at 2 megapixels. A step takes longer with each (6 s with one at 1024 x 1024, 50 s with seven). FLUX.3 klein edits from up to four references at 1024 x 1024, Ideogram 4.6 from one.

`Seed` is used as it is given, for images, songs and videos alike: the same seed with the same request gives the same output, 0 is a seed like any other and a negative seed is taken as 0. Pick a random seed yourself for a random result.

`FastFlowLMOptions.IsLowMemory` loads an image, music or video model in low memory mode: each part (text encoder, weights, decoder) is loaded when it is used and released when it is done, and nothing is held between two requests. The output is the same; a request takes 5 to 12 s longer and a model with a large text encoder peaks 7 to 11 GB lower. The text of the last prompts is kept while the model is loaded, so the same prompt with a new seed does not run the text encoder again.

## Threads
A pipeline is used from one thread at a time: await each call before the next one, and do not `Unload` or `Dispose` it while a call is running (cancel the call and await it first). Two pipelines can run side by side, in one process or several: the NPU runs one job at a time, so their calls take turns (a token of a chat between two steps of an image), each slower while the other runs.

## Models
The model folder must be named as FastFlowLM names the model (the `name` in its `model_list.json`, e.g. `Qwen3.5-4B-NPU2`) and hold the files that list gives for it. The folder can be in any directory. The engine reads paths in the code page of the process: for folders with other characters in their names give the application a manifest with `activeCodePage` set to `UTF-8`, as Amuse.Host.FastFlowLM has.

Image, music and video models are not in that list: the folder describes itself and can have any name. It holds `model.config` (one archive with the model's description, schedules and tables) and the model's weight files (`transformer*.bin`, `text_*.bin`, `vae_decoder*.bin`, `vae_encoder*.bin`) and `tokenizer.json`; a folder of loose files with a `bundle.json` (as the exporters write it) loads too. `LoadAsync` asks StrixFlow what the folder holds (`sf_model_kind`), so a folder without either is taken for a language or speech model. A model folder is untrusted input (a download): StrixFlow checks every file name, offset and size the model's files give before it uses them, and the load fails with a message naming the file and what is wrong. The converted models are at [huggingface.co/saddam213](https://huggingface.co/saddam213), one repository a model (the names end in `-NPU2`).

`FastFlowLMOptions.ComponentPaths` lists folders a weight file or the tokenizer may be in when the model folder does not hold it, looked in in order: a text encoder or VAE that several models share is then on disk once. `model.config` records the size and a fingerprint of each weight file the model reads, and the load fails with the file's name, the folder it was found in and what is wrong when a file found is not that one (another model's, or truncated) or is missing.

## Native Library
The package includes `StrixFlow.dll`, a C interface over the FastFlowLM engine. It only works with the FastFlowLM version it was built against (the load refuses another), it is built from the StrixFlow sources. `FastFlowLMBackend` adds it to the runtime every time it sets up or loads the environment, so a newer package replaces the library an earlier one installed, without downloading the runtime again.

FastFlowLM has no image models, so the NPU kernels of the image, music and video models are built into `StrixFlow.dll`, compressed, and read from it when a model loads: nothing is installed into the runtime for them. A kernel set only works with the model it was built for, how it is built is in the same repository. A kernel set folder passed when the model is loaded (`FastFlowLMOptions.KernelsPath`) is used instead of the built-in set, for testing a kernel set of your own; so is a folder named `open_kernels` in the model folder, but only when the environment variable `STRIXFLOW_LOCAL_KERNELS` is set (not empty, not `0`), so that a downloaded model folder cannot choose the code the NPU runs.
