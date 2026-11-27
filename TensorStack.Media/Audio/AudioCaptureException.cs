// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// The exception thrown when a recording device can't be captured.
    /// </summary>
    public sealed class AudioCaptureException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AudioCaptureException"/> class.
        /// </summary>
        /// <param name="errorCode">The Windows multimedia error code.</param>
        public AudioCaptureException(uint errorCode)
            : base($"Audio capture failed with error {errorCode}.")
        {
            ErrorCode = errorCode;
        }

        public uint ErrorCode { get; }
    }
}
