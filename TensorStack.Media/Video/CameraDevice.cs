// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

namespace TensorStack.Media.Video
{
    /// <summary>
    /// A camera attached to the system.
    /// </summary>
    /// <param name="Index">The device index.</param>
    /// <param name="Name">The device name.</param>
    public sealed record CameraDevice(int Index, string Name);
}
