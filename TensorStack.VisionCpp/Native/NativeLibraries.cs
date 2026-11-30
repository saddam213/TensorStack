using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using TensorStack.Common;
using TensorStack.Common.Hardware;
using TensorStack.VisionCpp.Common;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// Loads the ncnn and vision.cpp native libraries and owns the process wide device state.
    /// </summary>
    internal static unsafe partial class NativeLibraries
    {
        private const string VulkanDeviceVariable = "GGML_VK_VISIBLE_DEVICES";
        private static readonly Lock _syncLock = new Lock();
        private static nint _ncnnHandle;
        private static nint _visionCppHandle;
        private static string _libraryDirectory;
        private static BackendInfo _backendInfo;
        private static nint _visionCppCpuDevice;
        private static nint _visionCppGpuDevice;
        private static int _visionCppVulkanIndex = -1;
        private static bool _visionCppBackendsLoaded;

        /// <summary>
        /// Loads the native libraries from the specified directory.
        /// </summary>
        /// <param name="backendInfo">The backend information.</param>
        /// <param name="libraryPath">The library path.</param>
        /// <returns><c>true</c> if both libraries are loaded, <c>false</c> otherwise.</returns>
        internal static bool LoadNativeLibrary(out BackendInfo backendInfo, string libraryPath = null)
        {
            lock (_syncLock)
            {
                backendInfo = _backendInfo;
                if (_ncnnHandle != nint.Zero && _visionCppHandle != nint.Zero)
                    return true;

                var currentDirectory = Environment.CurrentDirectory;
                var workingDirectory = string.IsNullOrEmpty(libraryPath)
                    ? AppContext.BaseDirectory
                    : Path.GetFullPath(libraryPath);
                var ncnnPath = Path.Combine(workingDirectory, $"{NcnnApi.LibraryName}.dll");
                var visionCppPath = Path.Combine(workingDirectory, $"{VisionCppApi.LibraryName}.dll");
                if (!File.Exists(ncnnPath) || !File.Exists(visionCppPath))
                    return false;

                try
                {
                    Environment.CurrentDirectory = workingDirectory;
                    if (!NativeLibrary.TryLoad(ncnnPath, out nint ncnnHandle))
                        return false;

                    if (!NativeLibrary.TryLoad(visionCppPath, out nint visionCppHandle))
                        return false;

                    _ncnnHandle = ncnnHandle;
                    _visionCppHandle = visionCppHandle;
                    _libraryDirectory = workingDirectory;
                }
                finally
                {
                    Environment.CurrentDirectory = currentDirectory;
                }

                _backendInfo = backendInfo = GetBackendInfo();
                return true;
            }
        }


        /// <summary>
        /// Sets the Vulkan device the vision.cpp backends bind to when they load, ignored once they are loaded.
        /// Set it before loading a CPU model, the backends load once per process and a later GPU model can only use this device.
        /// </summary>
        /// <param name="deviceIndex">Index of the Vulkan device, -1 for none.</param>
        internal static void SetVulkanDevice(int deviceIndex)
        {
            lock (_syncLock)
            {
                if (_visionCppBackendsLoaded || deviceIndex < 0)
                    return;

                BindVulkanDevice(deviceIndex);
            }
        }


        /// <summary>
        /// Gets the vision.cpp device for the specified device index, the Vulkan device is fixed for the life of the process.
        /// </summary>
        /// <param name="deviceIndex">Index of the Vulkan device, -1 for CPU.</param>
        /// <returns>The native device handle.</returns>
        internal static nint GetVisionCppDevice(int deviceIndex)
        {
            lock (_syncLock)
            {
                ThrowIfNotLoaded();
                if (!_visionCppBackendsLoaded)
                {
                    if (deviceIndex >= 0)
                        BindVulkanDevice(deviceIndex);

                    VisionCppApi.visp_backend_load_all(_libraryDirectory);
                    _visionCppBackendsLoaded = true;
                }

                if (deviceIndex < 0)
                {
                    if (_visionCppCpuDevice == nint.Zero)
                        _visionCppCpuDevice = CreateVisionCppDevice(VisionCppApi.BackendTypeCpu);
                    return _visionCppCpuDevice;
                }

                if (_visionCppVulkanIndex < 0)
                    throw new InvalidOperationException($"vision.cpp backends were loaded without a Vulkan device, Vulkan device {deviceIndex} can't be used until the process restarts");
                if (_visionCppVulkanIndex != deviceIndex)
                    throw new InvalidOperationException($"vision.cpp is already bound to Vulkan device {_visionCppVulkanIndex}, a process can only use one Vulkan device");

                if (_visionCppGpuDevice == nint.Zero)
                    _visionCppGpuDevice = CreateVisionCppDevice(VisionCppApi.BackendTypeVulkan);
                return _visionCppGpuDevice;
            }
        }


        /// <summary>
        /// Makes only the specified Vulkan device visible to the vision.cpp backends, read once when they load.
        /// </summary>
        /// <param name="deviceIndex">Index of the Vulkan device.</param>
        private static void BindVulkanDevice(int deviceIndex)
        {
            SetEnvironmentVariable(VulkanDeviceVariable, deviceIndex.ToString());
            _visionCppVulkanIndex = deviceIndex;
        }


        /// <summary>
        /// Gets the description of a vision.cpp device.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <returns>System.String.</returns>
        internal static string GetVisionCppDeviceDescription(nint device)
        {
            return Utf8StringMarshaller.ConvertToManaged(VisionCppApi.visp_device_description(device))?.Trim();
        }


        /// <summary>
        /// Gets the last vision.cpp error message.
        /// </summary>
        /// <returns>System.String.</returns>
        internal static string GetVisionCppError()
        {
            return Utf8StringMarshaller.ConvertToManaged(VisionCppApi.visp_get_last_error());
        }


        /// <summary>
        /// Throws if the native libraries are not loaded.
        /// </summary>
        internal static void ThrowIfNotLoaded()
        {
            if (_ncnnHandle == nint.Zero || _visionCppHandle == nint.Zero)
                throw new InvalidOperationException("The Vision.cpp native libraries are not loaded, initialize VisionCppBackend first");
        }


        /// <summary>
        /// Creates a vision.cpp device.
        /// </summary>
        /// <param name="backendType">Type of the backend.</param>
        /// <returns>The native device handle.</returns>
        private static nint CreateVisionCppDevice(int backendType)
        {
            if (VisionCppApi.visp_device_init(backendType, out nint device) == 0)
                throw new InvalidOperationException($"Failed to initialize vision.cpp device: {GetVisionCppError()}");

            return device;
        }


        /// <summary>
        /// Gets the backend information.
        /// </summary>
        /// <returns>VisionCppBackendInfo.</returns>
        private static BackendInfo GetBackendInfo()
        {
            var deviceCount = NcnnApi.ncnn_get_gpu_count();
            var devices = new BackendDevice[deviceCount];
            for (int i = 0; i < deviceCount; i++)
            {
                var name = Utf8StringMarshaller.ConvertToManaged(NcnnApi.ncnn_gpu_info_device_name(NcnnApi.ncnn_get_gpu_info(i)));
                devices[i] = new BackendDevice { Index = i, Type = DeviceType.GPU, Name = name };
            }
            return new BackendInfo
            {
                Devices = devices,
                NcnnVersion = Utf8StringMarshaller.ConvertToManaged(NcnnApi.ncnn_version()),
                VisionCppVersion = VisionCppApi.LibraryVersion
            };
        }


        /// <summary>
        /// Sets an environment variable for both the process and the C runtime the native libraries read from.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="value">The value.</param>
        private static void SetEnvironmentVariable(string name, string value)
        {
            Environment.SetEnvironmentVariable(name, value);
            _putenv_s(name, value);
        }


        [LibraryImport("ucrtbase", EntryPoint = nameof(_putenv_s), StringMarshalling = StringMarshalling.Utf8)]
        private static partial int _putenv_s(string name, string value);
    }
}
