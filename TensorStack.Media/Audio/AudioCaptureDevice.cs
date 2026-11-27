// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// A Windows audio recording device.
    /// </summary>
    /// <param name="Index">The device index.</param>
    /// <param name="Name">The device name.</param>
    /// <param name="IsDefault">if set to <c>true</c> this is the default Windows recording device.</param>
    public sealed record AudioCaptureDevice(int Index, string Name, bool IsDefault);
}
