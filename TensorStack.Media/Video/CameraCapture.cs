// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// Captures frames from the cameras attached to the system, with OpenCV over Windows Media Foundation.
    /// </summary>
    public static class CameraCapture
    {
        private const int FrameBufferCount = 8;
        private const int MaxStartFailures = 20;
        private const int MaxReadFailures = 60;
        private const int ReadRetryMilliseconds = 50;
        private const uint MediaFoundationVersion = 0x00020070;
        private const uint MediaFoundationLite = 1;
        private const int ReleaseMethod = 2;
        private const int GetAllocatedStringMethod = 13;
        private const int SetGuidMethod = 24;
        private static readonly Guid SourceTypeKey = new Guid("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
        private static readonly Guid VideoCaptureSource = new Guid("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
        private static readonly Guid FriendlyNameKey = new Guid("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");

        /// <summary>
        /// Gets the cameras attached to the system, an empty list if there are none or they can't be read.
        /// </summary>
        public static IReadOnlyList<CameraDevice> GetDevices()
        {
            try
            {
                return ReadDevices();
            }
            catch (Exception)
            {
                // Media Foundation is not installed (Windows N editions without the Media Feature Pack)
                return [];
            }
        }


        /// <summary>
        /// Captures a camera as a stream of frames, the camera uses the closest size and frame rate it supports.
        /// Frames are dropped if they are not read as fast as the camera sends them.
        /// </summary>
        /// <param name="device">The camera.</param>
        /// <param name="width">The frame width to request, zero for the camera default.</param>
        /// <param name="height">The frame height to request, zero for the camera default.</param>
        /// <param name="frameRate">The frame rate to request, zero for the camera default.</param>
        /// <param name="stopToken">The token that stops the capture, the stream then completes without an exception.</param>
        /// <exception cref="System.Exception">The camera could not be opened, or stopped sending frames</exception>
        public static async IAsyncEnumerable<CameraFrame> CaptureAsync(CameraDevice device, int width = 0, int height = 0, float frameRate = 0, [EnumeratorCancellation] CancellationToken stopToken = default)
        {
            ArgumentNullException.ThrowIfNull(device);

            var options = new BoundedChannelOptions(FrameBufferCount) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true };
            var frames = Channel.CreateBounded<CameraFrame>(options, droppedFrame => droppedFrame.Dispose());
            using (var captureCancellation = CancellationTokenSource.CreateLinkedTokenSource(stopToken))
            {
                var captureToken = captureCancellation.Token;
                var captureTask = Task.Factory.StartNew(() => Capture(device, width, height, frameRate, frames.Writer, captureToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                try
                {
                    await foreach (var frame in frames.Reader.ReadAllAsync(CancellationToken.None))
                    {
                        yield return frame;
                    }
                }
                finally
                {
                    await captureCancellation.CancelAsync();
                    await captureTask;

                    // Frames captured but never read
                    while (frames.Reader.TryRead(out var frame))
                    {
                        frame.Dispose();
                    }
                }
            }
        }


        /// <summary>
        /// Captures the camera until cancelled, the writer is completed with the exception if the capture fails.
        /// </summary>
        /// <param name="device">The camera.</param>
        /// <param name="width">The frame width to request, zero for the camera default.</param>
        /// <param name="height">The frame height to request, zero for the camera default.</param>
        /// <param name="frameRate">The frame rate to request, zero for the camera default.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static void Capture(CameraDevice device, int width, int height, float frameRate, ChannelWriter<CameraFrame> writer, CancellationToken cancellationToken)
        {
            try
            {
                MediaManager.ConfigureOpenCv();
                using (var capture = new VideoCapture(device.Index, VideoCaptureAPIs.MSMF))
                {
                    if (!capture.IsOpened())
                        throw new Exception($"Failed to open camera '{device.Name}'.");

                    // Format, the camera uses the closest it supports
                    if (width > 0 && height > 0)
                    {
                        capture.Set(VideoCaptureProperties.FrameWidth, width);
                        capture.Set(VideoCaptureProperties.FrameHeight, height);
                    }
                    if (frameRate > 0)
                        capture.Set(VideoCaptureProperties.Fps, frameRate);

                    using (var frame = new Mat())
                    using (var converted = new Mat())
                    {
                        var failures = 0;
                        var hasFrames = false;
                        while (!cancellationToken.IsCancellationRequested)
                        {
                            if (!capture.Read(frame) || frame.Empty())
                            {
                                failures++;
                                if (!hasFrames && failures >= MaxStartFailures)
                                    throw new Exception($"Camera '{device.Name}' did not send any frames.");
                                if (failures >= MaxReadFailures)
                                    throw new Exception($"Camera '{device.Name}' stopped sending frames.");

                                Thread.Sleep(ReadRetryMilliseconds);
                                continue;
                            }

                            var timestamp = Stopwatch.GetTimestamp();
                            failures = 0;
                            hasFrames = true;
                            writer.TryWrite(new CameraFrame(ToColor(frame, converted), timestamp));
                        }
                    }
                }
                writer.TryComplete();
            }
            catch (Exception ex)
            {
                writer.TryComplete(ex);
            }
        }


        /// <summary>
        /// Converts a camera frame to 8 bit BGR, most cameras already send this.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="converted">The matrix the frame is converted into, when it needs to be.</param>
        /// <exception cref="System.Exception">The frame format is not supported</exception>
        private static Mat ToColor(Mat frame, Mat converted)
        {
            if (frame.Depth() != MatType.CV_8U)
                throw new Exception($"Camera frame format {frame.Type()} is not supported.");

            switch (frame.Channels())
            {
                case 3:
                    return frame;
                case 1:
                    Cv2.CvtColor(frame, converted, ColorConversionCodes.GRAY2BGR);
                    return converted;
                case 4:
                    Cv2.CvtColor(frame, converted, ColorConversionCodes.BGRA2BGR);
                    return converted;
                default:
                    throw new Exception($"Camera frame format {frame.Type()} is not supported.");
            }
        }


        /// <summary>
        /// Reads the video capture sources from Media Foundation, the same list and order OpenCV opens cameras by index from.
        /// </summary>
        private static unsafe List<CameraDevice> ReadDevices()
        {
            var devices = new List<CameraDevice>();
            if (MFStartup(MediaFoundationVersion, MediaFoundationLite) < 0)
                return devices;

            var attributes = nint.Zero;
            var sources = nint.Zero;
            try
            {
                // Sources
                var sourceTypeKey = SourceTypeKey;
                var videoCaptureSource = VideoCaptureSource;
                if (MFCreateAttributes(out attributes, 1) < 0)
                    return devices;

                var setGuid = (delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)GetMethod(attributes, SetGuidMethod);
                if (setGuid(attributes, &sourceTypeKey, &videoCaptureSource) < 0)
                    return devices;

                if (MFEnumDeviceSources(attributes, out sources, out var count) < 0)
                    return devices;

                // Names
                for (int i = 0; i < count; i++)
                {
                    var source = Marshal.ReadIntPtr(sources, i * nint.Size);
                    try
                    {
                        devices.Add(new CameraDevice(i, GetName(source) ?? $"Camera {i + 1}"));
                    }
                    finally
                    {
                        Release(source);
                    }
                }
                return devices;
            }
            finally
            {
                if (sources != nint.Zero)
                    Marshal.FreeCoTaskMem(sources);
                if (attributes != nint.Zero)
                    Release(attributes);

                MFShutdown();
            }
        }


        /// <summary>
        /// Gets the name of a video capture source, null if it has none.
        /// </summary>
        /// <param name="source">The source.</param>
        private static unsafe string GetName(nint source)
        {
            var key = FriendlyNameKey;
            var value = nint.Zero;
            var length = 0u;
            var getAllocatedString = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, uint*, int>)GetMethod(source, GetAllocatedStringMethod);
            if (getAllocatedString(source, &key, &value, &length) < 0 || value == nint.Zero)
                return null;

            try
            {
                var name = Marshal.PtrToStringUni(value, (int)length);
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
            finally
            {
                Marshal.FreeCoTaskMem(value);
            }
        }


        /// <summary>
        /// Gets a method of a COM object from its method table.
        /// </summary>
        /// <param name="instance">The COM object.</param>
        /// <param name="index">The method index.</param>
        private static unsafe nint GetMethod(nint instance, int index)
        {
            return (*(nint**)instance)[index];
        }


        /// <summary>
        /// Releases a COM object.
        /// </summary>
        /// <param name="instance">The COM object.</param>
        private static unsafe void Release(nint instance)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)GetMethod(instance, ReleaseMethod))(instance);
        }


        [DllImport("mfplat.dll")]
        private static extern int MFStartup(uint version, uint flags);

        [DllImport("mfplat.dll")]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll")]
        private static extern int MFCreateAttributes(out nint attributes, uint initialSize);

        [DllImport("mf.dll")]
        private static extern int MFEnumDeviceSources(nint attributes, out nint sources, out uint count);
    }
}
