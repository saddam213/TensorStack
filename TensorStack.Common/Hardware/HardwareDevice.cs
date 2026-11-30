// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// A GPU adapter with its PCI bus and driver information.
    /// </summary>
    public sealed record GPUDevice
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GPUDevice"/> class.
        /// </summary>
        /// <param name="adapter">The adapter.</param>
        public GPUDevice(AdapterInfo adapter)
        {
            Id = (int)adapter.Id;
            AdapterInfo = adapter;
            Name = adapter.Description;
            PCIAddress = AdapterInterop.GetAdapterAddress(adapter.AdapterLuid);
            HardwareLUID = HardwareDevices.GetLuid(adapter.AdapterLuid);
            DriverVersion = adapter.DriverVersion;
            MemoryTotal = adapter.DedicatedVideoMemory / 1024f / 1024f;
            SharedMemoryTotal = adapter.SharedSystemMemory / 1024f / 1024f;
            AdapterId = HardwareDevices.GetAdapterId(adapter.AdapterLuid);
        }

        public int Id { get; }
        public string Name { get; }
        public HardwareAddress PCIAddress { get; }
        public int PCIBusId => PCIAddress?.Bus ?? -1;
        public long HardwareLUID { get; }
        public string AdapterId { get; }
        public string DriverVersion { get; }
        public float MemoryTotal { get; }
        public float SharedMemoryTotal { get; }
        public AdapterInfo AdapterInfo { get; }
    }


    /// <summary>
    /// An NPU adapter with its driver information.
    /// </summary>
    public sealed record NPUDevice
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NPUDevice"/> class.
        /// </summary>
        /// <param name="adapter">The adapter.</param>
        public NPUDevice(AdapterInfo adapter)
        {
            Id = (int)adapter.Id;
            AdapterInfo = adapter;
            Name = adapter.Description;
            DriverVersion = adapter.DriverVersion;
            MemoryTotal = adapter.SharedSystemMemory / 1024f / 1024f;
            AdapterId = HardwareDevices.GetAdapterId(adapter.AdapterLuid);
        }

        public int Id { get; }
        public string Name { get; }
        public string AdapterId { get; }
        public string DriverVersion { get; }
        public float MemoryTotal { get; }
        public AdapterInfo AdapterInfo { get; }
    }


    /// <summary>
    /// A GPU the backends can use, with its device for the load options and its index among the devices of the same vendor.
    /// </summary>
    public sealed record SupportedGPUDevice
    {
        public GPUDevice GPUDevice { get; init; }
        public Device Device { get; init; }
        public int VendorIndex { get; init; }
    }
}
