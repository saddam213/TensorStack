// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// A device as a backend lists it (llama.cpp, sd.cpp, ncnn).
    /// </summary>
    public sealed record BackendDevice
    {
        /// <summary>
        /// The index the backend selects the GPU by (e.g. 1 for vulkan1), -1 for a CPU device.
        /// </summary>
        public int Index { get; init; } = -1;

        /// <summary>
        /// The device type.
        /// </summary>
        public DeviceType Type { get; init; }

        /// <summary>
        /// The hardware name (e.g. NVIDIA GeForce RTX 4090).
        /// </summary>
        public string Name { get; init; }

        /// <summary>
        /// The backend's own device name in lowercase (e.g. vulkan0, cuda0), null when the backend has none.
        /// </summary>
        public string BackendName { get; init; }

        /// <summary>
        /// Whether the backend reports the GPU as integrated.
        /// </summary>
        public bool IsIntegrated { get; init; }

        /// <summary>
        /// The PCI address (domain:bus:device.function in hex), null when the backend does not report it (e.g. AMD on Vulkan).
        /// </summary>
        public string PciAddress { get; init; }

        /// <summary>
        /// The parsed PCI address, null when the backend does not report it.
        /// </summary>
        public HardwareAddress Address => HardwareAddress.Parse(PciAddress);
    }
}
