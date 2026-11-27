// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// Captures audio from the Windows recording devices, Windows converts the device format to the requested format.
    /// </summary>
    public static class AudioCapture
    {
        public const int DefaultChunkMilliseconds = 250;
        private const int BitsPerSample = 16;
        private const int BufferMilliseconds = 2000;
        private const int MinBufferCount = 8;
        private const int MaxBufferCount = 64;
        private const int WaitMilliseconds = 100;
        private const int DeviceNameLength = 32;
        private const uint WaveMapper = 0xFFFFFFFF;
        private const uint CallbackEvent = 0x00050000;
        private const uint HeaderDone = 0x00000001;
        private const uint QueryEndpointId = 0x0811;
        private const uint QueryEndpointIdSize = 0x0812;
        private const uint QueryPreferredDevice = 0x2015;
        private const ushort FormatPcm = 1;
        private const ushort VariantString = 31;
        private static readonly Guid FriendlyNameFormat = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private const uint FriendlyNameId = 14;

        /// <summary>
        /// Gets a value indicating whether a recording device is available.
        /// </summary>
        public static bool IsAvailable => waveInGetNumDevs() > 0;


        /// <summary>
        /// Gets the recording devices.
        /// </summary>
        public static IReadOnlyList<AudioCaptureDevice> GetDevices()
        {
            var devices = new List<AudioCaptureDevice>();
            var deviceCount = (int)waveInGetNumDevs();
            var defaultIndex = GetDefaultDeviceIndex(deviceCount);
            for (int i = 0; i < deviceCount; i++)
            {
                var name = GetEndpointName(i) ?? GetDeviceName(i);
                devices.Add(new AudioCaptureDevice(i, name, i == defaultIndex));
            }
            return devices;
        }


        /// <summary>
        /// Captures a recording device as a stream of audio chunks, Windows converts the device format to the requested format.
        /// </summary>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="device">The recording device, null for the default Windows recording device.</param>
        /// <param name="chunkMilliseconds">The length of each chunk in milliseconds.</param>
        /// <param name="stopToken">The token that stops the capture, the stream then completes without an exception.</param>
        /// <exception cref="AudioCaptureException">The device could not be captured</exception>
        public static async IAsyncEnumerable<AudioCaptureChunk> CaptureAsync(int sampleRate, int channels, AudioCaptureDevice device = default, int chunkMilliseconds = DefaultChunkMilliseconds, [EnumeratorCancellation] CancellationToken stopToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkMilliseconds);

            var deviceId = device == null ? WaveMapper : (uint)device.Index;
            var chunks = Channel.CreateUnbounded<AudioCaptureChunk>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            using (var captureCancellation = CancellationTokenSource.CreateLinkedTokenSource(stopToken))
            {
                var captureToken = captureCancellation.Token;
                var captureTask = Task.Factory.StartNew(() => Capture(deviceId, sampleRate, channels, chunkMilliseconds, chunks.Writer, captureToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                try
                {
                    await foreach (var chunk in chunks.Reader.ReadAllAsync(CancellationToken.None))
                    {
                        yield return chunk;
                    }
                }
                finally
                {
                    await captureCancellation.CancelAsync();
                    await captureTask;
                }
            }
        }


        /// <summary>
        /// Captures the recording device until cancelled, the writer is completed with the exception if the capture fails.
        /// </summary>
        /// <param name="deviceId">The device identifier.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="chunkMilliseconds">The length of each chunk in milliseconds.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static void Capture(uint deviceId, int sampleRate, int channels, int chunkMilliseconds, ChannelWriter<AudioCaptureChunk> writer, CancellationToken cancellationToken)
        {
            var device = nint.Zero;
            var headers = new nint[Math.Clamp(BufferMilliseconds / chunkMilliseconds, MinBufferCount, MaxBufferCount)];
            var headerSize = Marshal.SizeOf<WaveHeader>();
            var blockAlign = channels * BitsPerSample / 8;
            var bufferLength = Math.Max(1, sampleRate * chunkMilliseconds / 1000) * blockAlign;
            var bufferTicks = Stopwatch.Frequency * chunkMilliseconds / 1000;
            try
            {
                using (var signal = new AutoResetEvent(false))
                {
                    var format = new WaveFormat
                    {
                        FormatTag = FormatPcm,
                        Channels = (ushort)channels,
                        SamplesPerSecond = (uint)sampleRate,
                        AverageBytesPerSecond = (uint)(sampleRate * blockAlign),
                        BlockAlign = (ushort)blockAlign,
                        BitsPerSample = BitsPerSample
                    };
                    ThrowIfFailed(waveInOpen(out device, deviceId, ref format, signal.SafeWaitHandle.DangerousGetHandle(), nint.Zero, CallbackEvent));

                    for (int i = 0; i < headers.Length; i++)
                    {
                        headers[i] = Marshal.AllocHGlobal(headerSize);
                        Marshal.StructureToPtr(new WaveHeader { Data = Marshal.AllocHGlobal(bufferLength), BufferLength = (uint)bufferLength }, headers[i], false);
                        ThrowIfFailed(waveInPrepareHeader(device, headers[i], (uint)headerSize));
                        ThrowIfFailed(waveInAddBuffer(device, headers[i], (uint)headerSize));
                    }

                    ThrowIfFailed(waveInStart(device));

                    var index = 0;
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        signal.WaitOne(WaitMilliseconds);
                        index = ReadBuffers(device, headers, index, sampleRate, channels, bufferTicks, writer, true);
                    }

                    waveInStop(device);
                    ReadBuffers(device, headers, index, sampleRate, channels, bufferTicks, writer, false);
                }
                writer.TryComplete();
            }
            catch (Exception ex)
            {
                writer.TryComplete(ex);
            }
            finally
            {
                if (device != nint.Zero)
                    waveInReset(device);

                foreach (var header in headers)
                {
                    if (header == nint.Zero)
                        continue;

                    if (device != nint.Zero)
                        waveInUnprepareHeader(device, header, (uint)headerSize);

                    Marshal.FreeHGlobal(Marshal.PtrToStructure<WaveHeader>(header).Data);
                    Marshal.FreeHGlobal(header);
                }

                if (device != nint.Zero)
                    waveInClose(device);
            }
        }


        /// <summary>
        /// Reads the buffers the device has filled, in the order they were queued.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="headers">The buffer headers.</param>
        /// <param name="index">The index of the next buffer the device fills.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="bufferTicks">The length of a full buffer in <see cref="Stopwatch"/> ticks.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="isRequeued">if set to <c>true</c> the buffers are queued again once read.</param>
        /// <returns>The index of the next buffer the device fills.</returns>
        private static int ReadBuffers(nint device, nint[] headers, int index, int sampleRate, int channels, long bufferTicks, ChannelWriter<AudioCaptureChunk> writer, bool isRequeued)
        {
            var timestamp = Stopwatch.GetTimestamp();
            var headerSize = (uint)Marshal.SizeOf<WaveHeader>();

            // Filled buffers
            var filledCount = 0;
            while (filledCount < headers.Length && IsFilled(headers[(index + filledCount) % headers.Length]))
            {
                filledCount++;
            }

            for (int i = 0; i < filledCount; i++)
            {
                var header = Marshal.PtrToStructure<WaveHeader>(headers[index]);
                var sampleCount = (int)header.BytesRecorded / (BitsPerSample / 8);
                sampleCount -= sampleCount % channels;
                if (sampleCount > 0)
                {
                    var pcm = new short[sampleCount];
                    var samples = new float[sampleCount];
                    Marshal.Copy(header.Data, pcm, 0, sampleCount);
                    for (int s = 0; s < sampleCount; s++)
                    {
                        samples[s] = pcm[s] / 32768f;
                    }

                    // The last buffer ended now, each buffer before it ended a buffer earlier
                    var chunkTimestamp = timestamp - (filledCount - 1 - i) * bufferTicks;
                    writer.TryWrite(new AudioCaptureChunk(samples, channels, sampleRate, chunkTimestamp));
                }

                if (isRequeued)
                    ThrowIfFailed(waveInAddBuffer(device, headers[index], headerSize));

                index = (index + 1) % headers.Length;
            }
            return index;
        }


        /// <summary>
        /// Determines whether the device has filled the buffer.
        /// </summary>
        /// <param name="header">The buffer header.</param>
        private static bool IsFilled(nint header)
        {
            return (Marshal.PtrToStructure<WaveHeader>(header).Flags & HeaderDone) != 0;
        }


        /// <summary>
        /// Gets the index of the default Windows recording device, the first device if it can't be read.
        /// </summary>
        /// <param name="deviceCount">The device count.</param>
        private static unsafe int GetDefaultDeviceIndex(int deviceCount)
        {
            uint deviceId = WaveMapper;
            uint flags = 0;
            var result = waveInMessage(new nint((long)WaveMapper), QueryPreferredDevice, (nint)(&deviceId), (nint)(&flags));
            return result == 0 && deviceId < deviceCount ? (int)deviceId : 0;
        }


        /// <summary>
        /// Gets the device name from its capabilities, Windows limits this name to 31 characters.
        /// </summary>
        /// <param name="deviceIndex">The device index.</param>
        private static string GetDeviceName(int deviceIndex)
        {
            var capabilities = new WaveCapabilities();
            if (waveInGetDevCapsW(deviceIndex, ref capabilities, (uint)Marshal.SizeOf<WaveCapabilities>()) == 0 && !string.IsNullOrEmpty(capabilities.Name))
                return capabilities.Name;

            return $"Microphone {deviceIndex + 1}";
        }


        /// <summary>
        /// Gets the full device name from its audio endpoint, null if it can't be read.
        /// </summary>
        /// <param name="deviceIndex">The device index.</param>
        private static unsafe string GetEndpointName(int deviceIndex)
        {
            try
            {
                // Endpoint id
                uint size = 0;
                if (waveInMessage(deviceIndex, QueryEndpointIdSize, (nint)(&size), nint.Zero) != 0 || size == 0)
                    return null;

                var endpointId = default(string);
                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (waveInMessage(deviceIndex, QueryEndpointId, buffer, (nint)size) != 0)
                        return null;

                    endpointId = Marshal.PtrToStringUni(buffer);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }

                // Name
                return GetEndpointName(endpointId);
            }
            catch (Exception)
            {
                // The audio endpoints can't be read, the device name is used
                return null;
            }
        }


        /// <summary>
        /// Gets the name of an audio endpoint, null if it can't be read.
        /// </summary>
        /// <param name="endpointId">The endpoint identifier.</param>
        private static string GetEndpointName(string endpointId)
        {
            var enumerator = (IEndpointEnumerator)new EndpointEnumerator();
            try
            {
                if (enumerator.GetDevice(endpointId, out var endpoint) != 0)
                    return null;

                try
                {
                    if (endpoint.OpenPropertyStore(0, out var properties) != 0)
                        return null;

                    try
                    {
                        var key = new PropertyKey { Format = FriendlyNameFormat, Id = FriendlyNameId };
                        if (properties.GetValue(ref key, out var value) != 0)
                            return null;

                        try
                        {
                            var name = value.Type == VariantString ? Marshal.PtrToStringUni(value.Value) : null;
                            return string.IsNullOrEmpty(name) ? null : name;
                        }
                        finally
                        {
                            PropVariantClear(ref value);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(properties);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(endpoint);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }


        /// <summary>
        /// Throws if the multimedia result is an error.
        /// </summary>
        /// <param name="result">The result.</param>
        private static void ThrowIfFailed(uint result)
        {
            if (result != 0)
                throw new AudioCaptureException(result);
        }


        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormat
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSecond;
            public uint AverageBytesPerSecond;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public nint Data;
            public uint BufferLength;
            public uint BytesRecorded;
            public nint User;
            public uint Flags;
            public uint Loops;
            public nint Next;
            public nint Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WaveCapabilities
        {
            public ushort ManufacturerId;
            public ushort ProductId;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = DeviceNameLength)]
            public string Name;
            public uint Formats;
            public ushort Channels;
            public ushort Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyValue
        {
            public ushort Type;
            public ushort Reserved1;
            public ushort Reserved2;
            public ushort Reserved3;
            public nint Value;
            public nint Reserved4;
        }


        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class EndpointEnumerator
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEndpointEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int stateMask, out nint endpoints);

            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out nint endpoint);

            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string endpointId, out IEndpoint endpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEndpoint
        {
            [PreserveSig]
            int Activate(ref Guid interfaceId, int context, nint activationParams, out nint instance);

            [PreserveSig]
            int OpenPropertyStore(int access, out IPropertyStore properties);
        }

        [ComImport]
        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out int count);

            [PreserveSig]
            int GetAt(int index, out PropertyKey key);

            [PreserveSig]
            int GetValue(ref PropertyKey key, out PropertyValue value);
        }


        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveInGetDevCapsW(nint deviceId, ref WaveCapabilities capabilities, uint size);

        [DllImport("winmm.dll")]
        private static extern uint waveInMessage(nint device, uint message, nint param1, nint param2);

        [DllImport("winmm.dll")]
        private static extern uint waveInOpen(out nint device, uint deviceId, ref WaveFormat format, nint callback, nint instance, uint flags);

        [DllImport("winmm.dll")]
        private static extern uint waveInPrepareHeader(nint device, nint header, uint size);

        [DllImport("winmm.dll")]
        private static extern uint waveInUnprepareHeader(nint device, nint header, uint size);

        [DllImport("winmm.dll")]
        private static extern uint waveInAddBuffer(nint device, nint header, uint size);

        [DllImport("winmm.dll")]
        private static extern uint waveInStart(nint device);

        [DllImport("winmm.dll")]
        private static extern uint waveInStop(nint device);

        [DllImport("winmm.dll")]
        private static extern uint waveInReset(nint device);

        [DllImport("winmm.dll")]
        private static extern uint waveInClose(nint device);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropertyValue value);
    }
}
