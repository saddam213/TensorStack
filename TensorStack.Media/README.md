# TensorStack.Media
Loading, saving and streaming of images, audio and video, using SkiaSharp, OpenCvSharp and FFmpeg.

## Nuget Package
[![Media Badge](https://img.shields.io/nuget/v/TensorStack.Media?color=4bc51e&label=TensorStack.Media)](https://www.nuget.org/packages/TensorStack.Media)


## Setup
Video and audio use FFmpeg, set its location and the temporary directory once at startup (defaults to `ffmpeg.exe`, `ffprobe.exe` and `Temp` in the working directory)
```csharp
MediaManager.Initialize("ffmpeg.exe", "ffprobe.exe", "Temp");
```
An FFmpeg failure throws with its error output, a cancelled operation stops the FFmpeg process.

---

## Images

### ImageInput
`ImageInput` extends `ImageTensor` with loading and saving images to disk
```csharp
var image = new ImageInput("Input.png");
var resized = new ImageInput("Input.png", 1024, 1024, ResizeMode.Crop);
await image.SaveAsync("Output.png");

// Any ImageTensor can be saved directly
await imageTensor.SaveAsync("Output.png");
```

---

## Video

### VideoInput
`VideoInput` extends `VideoSequence`, a buffered video with all frames and audio in memory
```csharp
var video = new VideoInput("Input.mp4");
Console.WriteLine($"{video.FrameCount} frames @ {video.FrameRate}fps");
await video.SaveAsync("Output.mp4");
```

### VideoInputStream
`VideoInputStream` is a video backed by a file stream, loading frames on demand so long videos can be processed one frame at a time
```csharp
var stream = await VideoInputStream.CreateAsync("Input.mp4");
await foreach (var frame in stream.GetAsync())
{
    // Process frame
}

// Or chain a pipeline and save the result, with the source audio track
await pipeline.RunAsync(new UpscaleStreamOptions { Stream = stream.GetAsync() }).SaveAsync("Output.mp4", audioSourceFile: stream.SourceFile);

// Process every frame with buffered read, process and write, the audio track is written in the same pass
var result = await stream.ProcessAsync("Output.mp4", async frame => await ProcessFrameAsync(frame));

// Read frames into a VideoSequence, with the audio trimmed to the frames read
var sequence = await stream.GetSequenceAsync(512, 512, frameRateOverride: 24, ResizeMode.Crop, maxFrames: 81, includeAudio: true);

// Replace the audio track with another file or a mixed AudioTimeline
result = await result.AddAudioAsync("Music.mp3");
```
- `HasAudio` / `Audio` - The audio track info, null when the video has no audio

### VideoSequence
- `GetSequence` - A range of frames by index or time, the audio is trimmed to match

### VideoClip
`VideoClip` trims, crops, scales and changes the frame rate of a video in one pass, zero values keep the source value
```csharp
var clip = new VideoClip
{
    StartFrame = 48,
    FrameCount = 81,    // Exactly 81 frames, zero to the end of the video
    FrameRate = 16,
    CropX = 280,
    CropY = 0,
    CropWidth = 720,    // The area of the picture to keep, zero for the whole picture
    CropHeight = 720,
    Width = 512,        // The area is scaled to this size, set only a width or height to keep its shape
    Height = 512
};

// To a new video file, the audio of the same time is added
var stream = await VideoInputStream.CreateAsync("Input.mp4");
var clipStream = await stream.CreateClipAsync("Clip.mp4", clip);

// Or in memory
var sequence = await new VideoInput("Input.mp4").GetClipAsync(clip);
```
Set `IsAudioEnabled = false` to drop the audio.

### VideoManager
- `LoadVideoInfoAsync` - Video info and thumbnail
- `LoadVideoSequenceAsync` - Load a `VideoSequence`, with optional size and frame rate overrides
- `WriteVideoStreamAsync` - Write a frame stream to a file, with optional frame processor and audio source

### Video encoding
Video is written by FFmpeg as H.264 (MP4) with the first encoder that works at the output size, the result is cached per size:
NVIDIA `h264_nvenc`, AMD `h264_amf`, Intel `h264_qsv`, then the CPU encoders `libopenh264` and `mpeg4` (MPEG-4 Part 2, for sizes the H.264 encoders can't take).
Odd sizes are rounded down to even. An audio track is encoded as AAC and padded or trimmed to the video length, in the same pass as the frames.
OpenCvSharp is used for reading video frames and cameras only.

---

## Audio

### AudioInput
`AudioInput` extends `AudioTensor` with loading and saving audio to disk. Audio is interleaved `[Samples, Channels]`, see [AudioTensor layout](../TensorStack.Common/README.md#audiotensor-layout)
```csharp
// Any audio or video file, converted to the sample rate and channels (default 16 kHz mono)
var audio = await AudioInput.CreateAsync("Input.mp3", sampleRate: 44100, channels: 2);
await audio.SaveAsync("Output.wav");

// Any AudioTensor can be saved, resampled or downmixed
await audioTensor.Resample(24000).ToMono().SaveAsync("Output.wav");
```

### AudioInputStream
`AudioInputStream` is audio backed by a file, loading data on demand
- `SampleRate` / `Channels` / `Duration` / `AudioCodec` - The audio stream info
- `GetAsync` - Load as `AudioInput`, at a sample rate and channel count or the source format when not set
- `MoveAsync` / `CopyAsync` - Move or copy the source file
- `CreateAsync` - Open a file

### AudioClip
`AudioClip` cuts a section of audio and converts its sample rate and channels, zero values keep the source value
```csharp
var clip = new AudioClip
{
    Start = TimeSpan.FromSeconds(5),
    Duration = TimeSpan.FromSeconds(10), // Exact length, past the end is filled with silence, zero to the end
    SampleRate = 16000,
    Channels = 1
};

// To a new audio file
var stream = await AudioInputStream.CreateAsync("Input.mp3");
var clipStream = await stream.CreateClipAsync("Clip.wav", clip);

// Or in memory
AudioTensor section = audioTensor.GetClip(clip);
```

### AudioManager
- `LoadInfoAsync` - Audio stream info, null when the file has no audio
- `LoadTensorAsync` - Load the audio track of an audio or video file as an `AudioTensor`, decoded as 32-bit float
- `SaveAudio` - Save an `AudioTensor`
- `AddAudioAsync` - Add the audio track of a file, or a mixed `AudioTimeline`, to a video. The video is not encoded again, the audio is encoded as AAC and padded or trimmed to the video length, a source with no audio is skipped
- `CreateAudioTimelineAsync` - Mix an `AudioTimeline` of segments to a file

---

## Capture

### CameraCapture
`CameraCapture` reads the cameras attached to the system, with OpenCvSharp over Windows Media Foundation
```csharp
var cameras = CameraCapture.GetDevices();

// Frames are BGR24, the camera uses the closest size and frame rate it supports
await foreach (var frame in CameraCapture.CaptureAsync(cameras[0], 1280, 720, 30, stopToken))
{
    using (frame)
    {
        var image = frame.ToTensor();
        var cropped = frame.Resize(512, 512, ResizeMode.Crop);
    }
}
```
Cancelling the stop token ends the stream without an exception. Frame buffers are pooled, dispose each frame when it is no longer needed.

### CameraRecording
`CameraRecording` keeps camera frames in memory as JPEG and reads them back at a constant frame rate, cameras send frames at an uneven rate that drops in low light
```csharp
var recording = new CameraRecording();
recording.Add(frame);

// A VideoSequence or a video file, at a frame rate and an exact frame count (zero for the camera rate and the recorded length)
var sequence = await recording.ToSequenceAsync(frameRate: 16, frameCount: 81, audio: audioRecording);
await recording.SaveAsync("Output.mp4", frameRate: 16, frameCount: 81, audio: audioRecording);
```

### AudioCapture
`AudioCapture` reads the Windows recording devices, Windows converts the device format to the requested format
```csharp
var microphones = AudioCapture.GetDevices();

// Chunks are AudioTensors with the time they were captured, a null device is the default recording device
await foreach (var chunk in AudioCapture.CaptureAsync(sampleRate: 16000, channels: 1, device: microphones[0], stopToken: stopToken))
{
    // Process chunk
}
```

### AudioRecording
`AudioRecording` keeps captured chunks in memory. `GetAudio` returns the audio for a range of capture time (`Stopwatch` timestamps), so it lines up with camera frames captured on the same clock.
Pass one to a `CameraRecording` to add the audio recorded with the frames to its `VideoSequence` or video file.
