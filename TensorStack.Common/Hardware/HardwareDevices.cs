// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// Detects the GPU and NPU adapters and selects the GPUs the backends can use.
    /// </summary>
    public sealed class HardwareDevices
    {
        private readonly AdapterInfo[] _adapters;
        private readonly HashSet<Luid> _integratedAdapters;
        private readonly GPUDevice[] _gpuDevices;
        private readonly NPUDevice _npuDevice;

        /// <summary>
        /// Initializes a new instance of the <see cref="HardwareDevices"/> class.
        /// </summary>
        /// <param name="isLegacyDetection">List the adapters from DXGI only, without the DXCore type and flags.</param>
        public HardwareDevices(bool isLegacyDetection = false)
        {
            _adapters = isLegacyDetection
                ? AdapterInterop.GetAdaptersLegacy()
                : AdapterInterop.GetAdapters();
            _integratedAdapters = GetIntegratedAdapters();
            _gpuDevices = CreateGPUDevices();
            _npuDevice = CreateNPUDevice();
        }

        public AdapterInfo[] Adapters => _adapters ?? [];
        public GPUDevice[] GPUDevices => _gpuDevices ?? [];
        public NPUDevice NPUDevice => _npuDevice;


        /// <summary>
        /// Gets the GPUs the backends can use, one per PCI address as Windows can list a card more than once. The backend hosts match a device by PCI address and name,
        /// the indexes are only used when a backend can't list its devices: the device id is the index in high performance order,
        /// discrete before integrated, and the vendor index is the index among the devices of the same vendor in PCI address order (CUDA_DEVICE_ORDER=PCI_BUS_ID).
        /// </summary>
        public IReadOnlyList<SupportedGPUDevice> GetSupportedGPUDevices()
        {
            var gpuDevices = GPUDevices
                .Where(IsSupportedDevice)
                .OrderBy(x => x.AdapterInfo.IsIntegrated || _integratedAdapters.Contains(x.AdapterInfo.AdapterLuid))
                .ThenBy(x => x.Id)
                .GroupBy(x => x.PCIAddress)
                .Select(x => x.First())
                .ToList();

            var vendorIndexes = new Dictionary<GPUDevice, int>();
            foreach (var vendorDevices in gpuDevices.GroupBy(x => x.AdapterInfo.VendorId))
            {
                var vendorIndex = 0;
                foreach (var gpuDevice in OrderByAddress(vendorDevices))
                    vendorIndexes[gpuDevice] = vendorIndex++;
            }

            return [.. gpuDevices
                .Select((gpuDevice, deviceId) => new SupportedGPUDevice
                {
                    GPUDevice = gpuDevice,
                    Device = CreateDevice(gpuDevice, deviceId),
                    VendorIndex = vendorIndexes[gpuDevice]
                })
                .OrderBy(x => x.GPUDevice.Id)];
        }


        /// <summary>
        /// Gets the supported GPU with the adapter LUID, null when it isn't one of the supported GPUs.
        /// </summary>
        /// <param name="hardwareLuid">The adapter LUID, see <see cref="GPUDevice.HardwareLUID"/>.</param>
        public SupportedGPUDevice GetSupportedGPUDevice(long hardwareLuid)
        {
            return GetSupportedGPUDevices().FirstOrDefault(x => x.GPUDevice.HardwareLUID == hardwareLuid);
        }


        /// <summary>
        /// Matches a supported GPU to the GPUs in a backend's own device list, null when no backend GPU matches.
        /// The PCI address is matched first, then the name for the backend devices without an address (e.g. AMD on Vulkan),
        /// identical cards are told apart by their position among the GPUs with the same name in PCI address order.
        /// </summary>
        /// <param name="backendDevices">The backend devices, only the GPUs are matched.</param>
        /// <param name="gpuDevice">The selected GPU, null to match by name only.</param>
        /// <param name="deviceName">The device name, used when the GPU is null.</param>
        public BackendDevice SelectBackendDevice(IReadOnlyList<BackendDevice> backendDevices, SupportedGPUDevice gpuDevice, string deviceName)
        {
            var backendGPUs = GetBackendGPUs(backendDevices);
            if (backendGPUs.Count == 0)
                return null;

            var address = gpuDevice?.GPUDevice.PCIAddress;
            if (address is not null)
            {
                var addressDevice = backendGPUs.FirstOrDefault(x => x.Address == address);
                if (addressDevice is not null)
                    return addressDevice;
            }

            var name = gpuDevice?.GPUDevice.Name ?? deviceName;
            var namedDevices = backendGPUs
                .Where(x => x.Address is null && IsSameName(x.Name, name))
                .ToList();
            if (namedDevices.Count <= 1 || gpuDevice is null)
                return namedDevices.FirstOrDefault();

            var namePosition = OrderByAddress(GetSupportedGPUDevices().Select(x => x.GPUDevice).Where(x => IsSameName(x.Name, name)))
                .Select(x => x.HardwareLUID)
                .ToList()
                .IndexOf(gpuDevice.GPUDevice.HardwareLUID);
            return namePosition >= 0 && namePosition < namedDevices.Count
                ? namedDevices[namePosition]
                : namedDevices[0];
        }


        /// <summary>
        /// Gets the GPUs in a backend's device list, the devices the backend can select by index.
        /// </summary>
        /// <param name="backendDevices">The backend devices.</param>
        public static IReadOnlyList<BackendDevice> GetBackendGPUs(IReadOnlyList<BackendDevice> backendDevices)
        {
            return [.. (backendDevices ?? []).Where(x => x.Type == DeviceType.GPU && x.Index >= 0)];
        }


        /// <summary>
        /// Determines whether two hardware names are the same device, ignoring case and surrounding whitespace.
        /// </summary>
        /// <param name="name">The first name.</param>
        /// <param name="otherName">The second name.</param>
        public static bool IsSameName(string name, string otherName)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(otherName))
                return false;

            return string.Equals(name.Trim(), otherName.Trim(), StringComparison.OrdinalIgnoreCase);
        }


        /// <summary>
        /// Gets the LUID as a 64 bit value, 0 when the high part is negative.
        /// </summary>
        /// <param name="luid">The LUID.</param>
        internal static long GetLuid(Luid luid)
        {
            if (luid.HighPart < 0)
                return 0;

            return ((long)(uint)luid.HighPart << 32) | luid.LowPart;
        }


        /// <summary>
        /// Gets the adapter id the GPU performance counters use.
        /// </summary>
        /// <param name="luid">The LUID.</param>
        internal static string GetAdapterId(Luid luid)
        {
            return $"luid_0x{luid.HighPart:X8}_0x{luid.LowPart:X8}_phys_0";
        }


        /// <summary>
        /// Creates the GPU devices.
        /// </summary>
        private GPUDevice[] CreateGPUDevices()
        {
            try
            {
                return Adapters
                    .Where(x => x.Type == AdapterType.GPU)
                    .Select(x => new GPUDevice(x))
                    .ToArray();
            }
            catch (Exception)
            {
                return [];
            }
        }


        /// <summary>
        /// Creates the NPU device.
        /// </summary>
        private NPUDevice CreateNPUDevice()
        {
            try
            {
                return Adapters
                    .Where(x => x.IsHardware && x.Type == AdapterType.NPU)
                    .Select(x => new NPUDevice(x))
                    .FirstOrDefault();
            }
            catch (Exception)
            {
                return default;
            }
        }


        /// <summary>
        /// Gets the integrated adapters from DXCore, the legacy adapter list has no integrated flag, empty when DXCore is unavailable.
        /// </summary>
        private static HashSet<Luid> GetIntegratedAdapters()
        {
            try
            {
                return AdapterInterop.GetAdaptersCore()
                    .Where(x => x.IsIntegrated)
                    .Select(x => x.AdapterLuid)
                    .ToHashSet();
            }
            catch (Exception)
            {
                return [];
            }
        }


        /// <summary>
        /// Orders GPUs by PCI address, bus then device then function, the order CUDA_DEVICE_ORDER=PCI_BUS_ID uses.
        /// </summary>
        /// <param name="gpuDevices">The GPUs.</param>
        private static IEnumerable<GPUDevice> OrderByAddress(IEnumerable<GPUDevice> gpuDevices)
        {
            return gpuDevices
                .OrderBy(x => x.PCIAddress?.Bus ?? -1)
                .ThenBy(x => x.PCIAddress?.Device ?? -1)
                .ThenBy(x => x.PCIAddress?.Function ?? -1);
        }


        /// <summary>
        /// Determines whether the GPU is a hardware adapter on a PCI bus from a supported vendor.
        /// </summary>
        /// <param name="gpuDevice">The GPU device.</param>
        private static bool IsSupportedDevice(GPUDevice gpuDevice)
        {
            var adapter = gpuDevice.AdapterInfo;
            if (!adapter.IsHardware || gpuDevice.PCIBusId < 0 || gpuDevice.HardwareLUID <= 0 || gpuDevice.HardwareLUID >= uint.MaxValue)
                return false;

            var vendor = (VendorType)(int)adapter.VendorId;
            return vendor != VendorType.CPU && Enum.IsDefined(vendor);
        }


        /// <summary>
        /// Creates the device for a GPU.
        /// </summary>
        /// <param name="gpuDevice">The GPU device.</param>
        /// <param name="deviceId">The device index in high performance order.</param>
        private static Device CreateDevice(GPUDevice gpuDevice, int deviceId)
        {
            var adapter = gpuDevice.AdapterInfo;
            return new Device
            {
                Id = gpuDevice.Id,
                DeviceId = deviceId,
                Name = gpuDevice.Name,
                Type = DeviceType.GPU,
                Vendor = (VendorType)(int)adapter.VendorId,
                Memory = (int)(adapter.DedicatedVideoMemory / 1024 / 1024),
                HardwareID = (int)adapter.DeviceId,
                HardwareLUID = (int)gpuDevice.HardwareLUID,
                HardwareVendorId = (int)adapter.VendorId
            };
        }
    }
}
