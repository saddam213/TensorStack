# TensorStack.Common
`TensorStack.Common` is the core library shared by every TensorStack package.

## Nuget Package
[![Common Badge](https://img.shields.io/nuget/v/TensorStack.Common?color=4bc51e&label=TensorStack.Common)](https://www.nuget.org/packages/TensorStack.Common)

It contains:
- **Tensors** - `Tensor<T>`, `TensorSpan`, and the media tensors `ImageTensor`, `AudioTensor` and `VideoSequence` / `VideoFrame`
- **Media base classes** - `ImageInputBase`, `AudioInputBase`, `VideoInputBase` and the stream bases, implemented by [TensorStack.Media](../TensorStack.Media/README.md)
- **Pipelines** - `IPipeline`, `IRunOptions`, `IRunProgress` and `RunProgress`
- **Backends** - the `Backend` base class, `BackendConfig`, `BackendStatus` and `BackendType` used by the HuggingFace, stable-diffusion.cpp, llama.cpp and audio.cpp backends
- **Devices** - `Device`, `DeviceType` and `VendorType`
- **Vision** - coordinate types (`Coordinate`, `CoordinateBox`, `CoordinateResult`) and CLIP image helpers
- **Common** - `TextInput`, `Normalization` and tensor extension methods
- **Jinja** - `JinjaTemplate` and `JinjaValue`, renders the Jinja chat templates of language models the way Hugging Face transformers does

## AudioTensor layout
`AudioTensor` has shape `[Samples, Channels]` and holds interleaved PCM floats in the range -1 to 1, frame by frame:
`s0_ch0, s0_ch1, s1_ch0, s1_ch1, ...`. This matches ffmpeg, WAV, stable-diffusion.cpp and audio.cpp, so the buffer is passed to them unchanged.
`audio[n, c]` is sample `n` of channel `c`. `Samples` is the count per channel, not the buffer length.
```csharp
var audio = new AudioTensor(interleaved, channels: 2, sampleRate: 48000);
float[] left = audio.GetChannel(0);
AudioTensor mono = audio.ToMono();
AudioTensor chunk = audio.GetSequence(1.5f, 2f);    // 2 seconds from 1.5 seconds

// PyTorch / NumPy use planar [Channels, Samples], convert at that boundary
float[] planar = audio.ToPlanar();
var fromTorch = AudioTensor.FromPlanar(planar, channels: 2, sampleRate: 48000);
```
