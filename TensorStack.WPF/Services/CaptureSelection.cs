// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// The camera and microphone last selected, shared by the capture dialog and the live audio input until the app is closed.
    /// </summary>
    internal static class CaptureSelection
    {
        /// <summary>
        /// Gets or sets the name of the camera last selected, null if none was.
        /// </summary>
        public static string Camera { get; set; }

        /// <summary>
        /// Gets or sets the name of the microphone last selected, null if none was.
        /// </summary>
        public static string Microphone { get; set; }
    }
}
