// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// Lists the display adapters from DXCore and DXGI, and reads their PCI address from the kernel graphics driver.
    /// </summary>
    public static class AdapterInterop
    {
        private const int DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE = 2;
        private const uint DXCORE_ADAPTER_PREFERENCE_HIGH_PERFORMANCE = 2;
        private const int KMTQAITYPE_ADAPTERADDRESS = 6;
        private static readonly Guid IID_IDXGIFactory6 = new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
        private static readonly Guid IID_IDXGIAdapter1 = new Guid("29038f61-3839-4626-91fd-086879011a05");
        private static readonly Guid IID_IDXGIDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        private static readonly Guid IID_IDXCoreAdapterFactory = new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06");
        private static readonly Guid IID_IDXCoreAdapterList = new Guid("526c7776-40e9-459b-b711-f32ad76dfc28");
        private static readonly Guid IID_IDXCoreAdapter = new Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
        private static readonly Guid DXCORE_HARDWARE_TYPE_ATTRIBUTE_GPU = new Guid("b69eb219-3ded-4464-979f-a00bd4687006");
        private static readonly Guid DXCORE_HARDWARE_TYPE_ATTRIBUTE_NPU = new Guid("d46140c4-add7-451b-9e56-06fe8c3b58ed");

        /// <summary>
        /// Gets the DXGI adapters merged with the DXCore adapters, the DXCore type and flags replace the DXGI values.
        /// </summary>
        public static AdapterInfo[] GetAdapters()
        {
            var adaptersDX = GetAdaptersLegacy();
            var adaptersDXCore = GetAdaptersCore();
            var mergedSet = new HashSet<AdapterInfo>(new LuidComparer());
            for (int i = 0; i < adaptersDX.Length; i++)
            {
                var adapterDX = adaptersDX[i];
                var adapterDXCore = adaptersDXCore.FirstOrDefault(x => x.AdapterLuid == adapterDX.AdapterLuid);
                if (adapterDXCore.DeviceId != 0)
                {
                    adapterDX.Type = adapterDXCore.Type;
                    adapterDX.IsDetachable = adapterDXCore.IsDetachable;
                    adapterDX.IsIntegrated = adapterDXCore.IsIntegrated;
                    adapterDX.IsHardware = adapterDXCore.IsHardware;
                    adapterDX.IsLegacy = adapterDXCore.IsLegacy;
                    mergedSet.Add(adapterDX);
                    continue;
                }
                mergedSet.Add(adapterDX);
            }

            mergedSet.UnionWith(adaptersDXCore);
            return mergedSet.ToArray();
        }


        /// <summary>
        /// Gets the GPU and NPU adapters from DXCore in high performance order, the DXGI adapters when DXCore or its hardware type filters are unavailable.
        /// </summary>
        public static AdapterInfo[] GetAdaptersCore()
        {
            return FilterAdapters(GetDXCoreAdapters() ?? GetDXGIAdapters());
        }


        /// <summary>
        /// Gets the GPU adapters from DXGI in high performance order.
        /// </summary>
        public static AdapterInfo[] GetAdaptersLegacy()
        {
            return FilterAdapters(GetDXGIAdapters());
        }


        /// <summary>
        /// Gets the PCI address of an adapter from the kernel graphics driver, null when the adapter has no PCI address (remote, software) or it can't be queried.
        /// </summary>
        /// <param name="adapterLuid">The adapter LUID.</param>
        public static HardwareAddress GetAdapterAddress(Luid adapterLuid)
        {
            try
            {
                var openAdapter = new OpenAdapterFromLuidArgs { AdapterLuid = adapterLuid };
                if (D3DKMTOpenAdapterFromLuid(ref openAdapter) != 0)
                    return null;

                try
                {
                    var address = new AdapterAddress();
                    var size = Marshal.SizeOf<AdapterAddress>();
                    var buffer = Marshal.AllocHGlobal(size);
                    try
                    {
                        var query = new QueryAdapterInfoArgs
                        {
                            Adapter = openAdapter.Adapter,
                            Type = KMTQAITYPE_ADAPTERADDRESS,
                            PrivateDriverData = buffer,
                            PrivateDriverDataSize = (uint)size
                        };
                        if (D3DKMTQueryAdapterInfo(ref query) != 0)
                            return null;

                        address = Marshal.PtrToStructure<AdapterAddress>(buffer);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }

                    if (address.BusNumber > int.MaxValue || address.DeviceNumber == ushort.MaxValue || address.FunctionNumber == ushort.MaxValue)
                        return null;

                    return new HardwareAddress
                    {
                        Bus = (int)address.BusNumber,
                        Device = (int)address.DeviceNumber,
                        Function = (int)address.FunctionNumber
                    };
                }
                finally
                {
                    var closeAdapter = new CloseAdapterArgs { Adapter = openAdapter.Adapter };
                    D3DKMTCloseAdapter(ref closeAdapter);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }


        /// <summary>
        /// Removes the Microsoft Basic Render Driver and duplicate adapters.
        /// </summary>
        /// <param name="adapters">The adapters.</param>
        private static AdapterInfo[] FilterAdapters(List<AdapterInfo> adapters)
        {
            var uniqueSet = new HashSet<AdapterInfo>(new LuidComparer());
            foreach (var adapter in adapters)
            {
                if (adapter.DeviceId == 0)
                    continue;
                if (adapter.DeviceId == 140 && adapter.VendorId == 5140)
                    continue;

                uniqueSet.Add(adapter);
            }
            return uniqueSet.ToArray();
        }


        /// <summary>
        /// Gets the adapters from IDXGIFactory6 in high performance order, empty when DXGI 1.6 is unavailable.
        /// </summary>
        private static List<AdapterInfo> GetDXGIAdapters()
        {
            var adapters = new List<AdapterInfo>();
            var factoryId = IID_IDXGIFactory6;
            if (CreateDXGIFactory1(ref factoryId, out var factory) < 0 || factory == IntPtr.Zero)
                return adapters;

            try
            {
                var enumAdapterByGpuPreference = GetComMethod<EnumAdapterByGpuPreferenceFn>(factory, 29);
                for (uint i = 0; ; i++)
                {
                    var adapterId = IID_IDXGIAdapter1;
                    if (enumAdapterByGpuPreference(factory, i, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, ref adapterId, out var adapter) < 0 || adapter == IntPtr.Zero)
                        break;

                    try
                    {
                        if (GetComMethod<GetDesc1Fn>(adapter, 10)(adapter, out var desc) < 0)
                            continue;

                        var deviceId = IID_IDXGIDevice;
                        var driverVersion = GetComMethod<CheckInterfaceSupportFn>(adapter, 9)(adapter, ref deviceId, out var umdVersion) >= 0
                            ? FormatDriverVersion((ulong)umdVersion)
                            : null;

                        adapters.Add(new AdapterInfo
                        {
                            Id = (uint)adapters.Count,
                            VendorId = desc.VendorId,
                            DeviceId = desc.DeviceId,
                            SubSysId = desc.SubSysId,
                            Revision = desc.Revision,
                            DedicatedVideoMemory = (ulong)desc.DedicatedVideoMemory,
                            DedicatedSystemMemory = (ulong)desc.DedicatedSystemMemory,
                            SharedSystemMemory = (ulong)desc.SharedSystemMemory,
                            AdapterLuid = desc.AdapterLuid,
                            Type = AdapterType.GPU,
                            IsHardware = desc.Flags == 0,
                            Description = desc.Description,
                            DriverVersion = driverVersion,
                            IsLegacy = true
                        });
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
            }
            catch (Exception)
            {
                return adapters;
            }
            finally
            {
                Marshal.Release(factory);
            }
            return adapters;
        }


        /// <summary>
        /// Gets the GPU then NPU adapters from DXCore, each in high performance order, null when DXCore or its hardware type filters are unavailable.
        /// </summary>
        private static List<AdapterInfo> GetDXCoreAdapters()
        {
            try
            {
                var factoryId = IID_IDXCoreAdapterFactory;
                if (DXCoreCreateAdapterFactory(ref factoryId, out var factory) < 0 || factory == IntPtr.Zero)
                    return null;

                try
                {
                    var gpuAdapters = GetDXCoreAdapters(factory, DXCORE_HARDWARE_TYPE_ATTRIBUTE_GPU, AdapterType.GPU);
                    if (gpuAdapters.IsNullOrEmpty())
                        return null;

                    var npuAdapters = GetDXCoreAdapters(factory, DXCORE_HARDWARE_TYPE_ATTRIBUTE_NPU, AdapterType.NPU) ?? [];
                    return [.. gpuAdapters, .. npuAdapters];
                }
                finally
                {
                    Marshal.Release(factory);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }


        /// <summary>
        /// Gets the DXCore adapters with a hardware type attribute in high performance order, null when the list can't be created.
        /// </summary>
        /// <param name="factory">The IDXCoreAdapterFactory.</param>
        /// <param name="hardwareType">The hardware type attribute.</param>
        /// <param name="adapterType">The adapter type.</param>
        private static List<AdapterInfo> GetDXCoreAdapters(IntPtr factory, Guid hardwareType, AdapterType adapterType)
        {
            var listId = IID_IDXCoreAdapterList;
            if (GetComMethod<CreateAdapterListFn>(factory, 3)(factory, 1, ref hardwareType, ref listId, out var list) < 0 || list == IntPtr.Zero)
                return null;

            try
            {
                var preference = DXCORE_ADAPTER_PREFERENCE_HIGH_PERFORMANCE;
                GetComMethod<SortFn>(list, 7)(list, 1, ref preference);

                var adapters = new List<AdapterInfo>();
                var adapterCount = GetComMethod<GetAdapterCountFn>(list, 4)(list);
                var getAdapter = GetComMethod<GetAdapterFn>(list, 3);
                for (uint i = 0; i < adapterCount; i++)
                {
                    var adapterId = IID_IDXCoreAdapter;
                    if (getAdapter(list, i, ref adapterId, out var adapter) < 0 || adapter == IntPtr.Zero)
                        return adapters;

                    try
                    {
                        adapters.Add(CreateDXCoreAdapterInfo(adapter, i, adapterType));
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
                return adapters;
            }
            finally
            {
                Marshal.Release(list);
            }
        }


        /// <summary>
        /// Creates the adapter information from the DXCore adapter properties.
        /// </summary>
        /// <param name="adapter">The IDXCoreAdapter.</param>
        /// <param name="index">The index in the sorted adapter list.</param>
        /// <param name="adapterType">The adapter type.</param>
        private static AdapterInfo CreateDXCoreAdapterInfo(IntPtr adapter, uint index, AdapterType adapterType)
        {
            var getProperty = GetComMethod<GetPropertyFn>(adapter, 6);
            var getPropertySize = GetComMethod<GetPropertySizeFn>(adapter, 7);
            var buffer = Marshal.AllocHGlobal(1024);
            try
            {
                var info = new AdapterInfo
                {
                    Id = index,
                    Type = adapterType,
                    IsLegacy = false
                };

                if (getProperty(adapter, DXCoreAdapterProperty.InstanceLuid, (nuint)Marshal.SizeOf<Luid>(), buffer) >= 0)
                    info.AdapterLuid = Marshal.PtrToStructure<Luid>(buffer);
                if (getProperty(adapter, DXCoreAdapterProperty.HardwareIDParts, (nuint)Marshal.SizeOf<DXCoreHardwareIDParts>(), buffer) >= 0)
                {
                    var hardwareId = Marshal.PtrToStructure<DXCoreHardwareIDParts>(buffer);
                    info.VendorId = hardwareId.VendorId;
                    info.DeviceId = hardwareId.DeviceId;
                    info.SubSysId = hardwareId.SubSystemId;
                    info.Revision = hardwareId.RevisionId;
                }

                info.DedicatedVideoMemory = GetDXCoreUInt64(getProperty, adapter, DXCoreAdapterProperty.DedicatedAdapterMemory, buffer);
                info.DedicatedSystemMemory = GetDXCoreUInt64(getProperty, adapter, DXCoreAdapterProperty.DedicatedSystemMemory, buffer);
                info.SharedSystemMemory = GetDXCoreUInt64(getProperty, adapter, DXCoreAdapterProperty.SharedSystemMemory, buffer);
                info.IsHardware = GetDXCoreBool(getProperty, adapter, DXCoreAdapterProperty.IsHardware, buffer);
                info.IsIntegrated = GetDXCoreBool(getProperty, adapter, DXCoreAdapterProperty.IsIntegrated, buffer);
                info.IsDetachable = GetDXCoreBool(getProperty, adapter, DXCoreAdapterProperty.IsDetachable, buffer);
                if (getProperty(adapter, DXCoreAdapterProperty.DriverVersion, sizeof(ulong), buffer) >= 0)
                    info.DriverVersion = FormatDriverVersion((ulong)Marshal.ReadInt64(buffer));
                if (getPropertySize(adapter, DXCoreAdapterProperty.DriverDescription, out var descriptionSize) >= 0 && descriptionSize > 0 && descriptionSize <= 1024
                    && getProperty(adapter, DXCoreAdapterProperty.DriverDescription, descriptionSize, buffer) >= 0)
                    info.Description = Marshal.PtrToStringAnsi(buffer);

                return info;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }


        /// <summary>
        /// Gets a size_t DXCore adapter property, 0 when unavailable.
        /// </summary>
        /// <param name="getProperty">The GetProperty method.</param>
        /// <param name="adapter">The IDXCoreAdapter.</param>
        /// <param name="property">The property.</param>
        /// <param name="buffer">The buffer, at least 8 bytes.</param>
        private static ulong GetDXCoreUInt64(GetPropertyFn getProperty, IntPtr adapter, DXCoreAdapterProperty property, IntPtr buffer)
        {
            return getProperty(adapter, property, (nuint)IntPtr.Size, buffer) >= 0
                ? (ulong)Marshal.ReadInt64(buffer)
                : 0;
        }


        /// <summary>
        /// Gets a BOOLEAN DXCore adapter property, false when unavailable.
        /// </summary>
        /// <param name="getProperty">The GetProperty method.</param>
        /// <param name="adapter">The IDXCoreAdapter.</param>
        /// <param name="property">The property.</param>
        /// <param name="buffer">The buffer, at least 1 byte.</param>
        private static bool GetDXCoreBool(GetPropertyFn getProperty, IntPtr adapter, DXCoreAdapterProperty property, IntPtr buffer)
        {
            return getProperty(adapter, property, 1, buffer) >= 0 && Marshal.ReadByte(buffer) != 0;
        }


        /// <summary>
        /// Formats a driver version, four 16 bit parts, the same as the Windows driver version.
        /// </summary>
        /// <param name="version">The version.</param>
        private static string FormatDriverVersion(ulong version)
        {
            return $"{(version >> 48) & 0xFFFF}.{(version >> 32) & 0xFFFF}.{(version >> 16) & 0xFFFF}.{version & 0xFFFF}";
        }


        /// <summary>
        /// Gets a COM method from the object's vtable.
        /// </summary>
        /// <typeparam name="T">The method delegate type.</typeparam>
        /// <param name="comObject">The COM object.</param>
        /// <param name="slot">The vtable slot, IUnknown is slots 0-2.</param>
        private static T GetComMethod<T>(IntPtr comObject, int slot) where T : Delegate
        {
            var vtable = Marshal.ReadIntPtr(comObject);
            return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
        }


        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

        [DllImport("dxcore.dll")]
        private static extern int DXCoreCreateAdapterFactory(ref Guid riid, out IntPtr factory);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapterFromLuidArgs openAdapter);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfoArgs queryAdapterInfo);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref CloseAdapterArgs closeAdapter);

        /// <summary>
        /// IDXGIFactory6::EnumAdapterByGpuPreference
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumAdapterByGpuPreferenceFn(IntPtr factory, uint adapter, int gpuPreference, ref Guid riid, out IntPtr adapterOut);

        /// <summary>
        /// IDXGIAdapter::CheckInterfaceSupport, returns the user mode driver version.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CheckInterfaceSupportFn(IntPtr adapter, ref Guid interfaceName, out long umdVersion);

        /// <summary>
        /// IDXGIAdapter1::GetDesc1
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetDesc1Fn(IntPtr adapter, out DXGIAdapterDesc1 desc);

        /// <summary>
        /// IDXCoreAdapterFactory::CreateAdapterList
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateAdapterListFn(IntPtr factory, uint numAttributes, ref Guid filterAttributes, ref Guid riid, out IntPtr adapterList);

        /// <summary>
        /// IDXCoreAdapterList::GetAdapter
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetAdapterFn(IntPtr adapterList, uint index, ref Guid riid, out IntPtr adapter);

        /// <summary>
        /// IDXCoreAdapterList::GetAdapterCount
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint GetAdapterCountFn(IntPtr adapterList);

        /// <summary>
        /// IDXCoreAdapterList::Sort
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SortFn(IntPtr adapterList, uint numPreferences, ref uint preferences);

        /// <summary>
        /// IDXCoreAdapter::GetProperty
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetPropertyFn(IntPtr adapter, DXCoreAdapterProperty property, nuint bufferSize, IntPtr propertyData);

        /// <summary>
        /// IDXCoreAdapter::GetPropertySize
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetPropertySizeFn(IntPtr adapter, DXCoreAdapterProperty property, out nuint bufferSize);

        /// <summary>
        /// DXCoreAdapterProperty, the properties read from a DXCore adapter.
        /// </summary>
        private enum DXCoreAdapterProperty : uint
        {
            InstanceLuid = 0,
            DriverVersion = 1,
            DriverDescription = 2,
            DedicatedAdapterMemory = 7,
            DedicatedSystemMemory = 8,
            SharedSystemMemory = 9,
            IsHardware = 11,
            IsIntegrated = 12,
            IsDetachable = 13,
            HardwareIDParts = 14
        }

        /// <summary>
        /// DXGI_ADAPTER_DESC1.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DXGIAdapterDesc1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public nuint DedicatedVideoMemory;
            public nuint DedicatedSystemMemory;
            public nuint SharedSystemMemory;
            public Luid AdapterLuid;
            public uint Flags;
        }

        /// <summary>
        /// DXCoreHardwareIDParts.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DXCoreHardwareIDParts
        {
            public uint VendorId;
            public uint DeviceId;
            public uint SubSystemId;
            public uint SubVendorId;
            public uint RevisionId;
        }

        /// <summary>
        /// D3DKMT_OPENADAPTERFROMLUID.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct OpenAdapterFromLuidArgs
        {
            public Luid AdapterLuid;
            public uint Adapter;
        }

        /// <summary>
        /// D3DKMT_QUERYADAPTERINFO.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct QueryAdapterInfoArgs
        {
            public uint Adapter;
            public int Type;
            public IntPtr PrivateDriverData;
            public uint PrivateDriverDataSize;
        }

        /// <summary>
        /// D3DKMT_ADAPTERADDRESS.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct AdapterAddress
        {
            public uint BusNumber;
            public uint DeviceNumber;
            public uint FunctionNumber;
        }

        /// <summary>
        /// D3DKMT_CLOSEADAPTER.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapterArgs
        {
            public uint Adapter;
        }
    }
}
