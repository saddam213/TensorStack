// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// A display adapter reported by DXCore or DXGI.
    /// </summary>
    public struct AdapterInfo
    {
        public uint Id;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public ulong DedicatedVideoMemory;
        public ulong DedicatedSystemMemory;
        public ulong SharedSystemMemory;
        public Luid AdapterLuid;
        public AdapterType Type;
        public bool IsHardware;
        public bool IsIntegrated;
        public bool IsDetachable;
        public string Description;
        public string DriverVersion;
        public bool IsLegacy;
    }


    /// <summary>
    /// The adapter hardware type.
    /// </summary>
    public enum AdapterType : uint
    {
        GPU = 0,
        NPU = 1,
        Other = 2
    }


    /// <summary>
    /// A locally unique adapter identifier.
    /// </summary>
    public struct Luid
    {
        public uint LowPart;
        public int HighPart;

        /// <summary>
        /// Determines whether the object is the same LUID.
        /// </summary>
        /// <param name="obj">The object.</param>
        public override bool Equals(object obj)
        {
            return obj is Luid other && this == other;
        }


        /// <summary>
        /// Gets the hash code.
        /// </summary>
        public override int GetHashCode()
        {
            return HashCode.Combine(LowPart, HighPart);
        }


        /// <summary>
        /// Determines whether two LUIDs are equal.
        /// </summary>
        /// <param name="left">The left LUID.</param>
        /// <param name="right">The right LUID.</param>
        public static bool operator ==(Luid left, Luid right)
        {
            return left.LowPart == right.LowPart && left.HighPart == right.HighPart;
        }


        /// <summary>
        /// Determines whether two LUIDs are not equal.
        /// </summary>
        /// <param name="left">The left LUID.</param>
        /// <param name="right">The right LUID.</param>
        public static bool operator !=(Luid left, Luid right)
        {
            return !(left == right);
        }
    }


    /// <summary>
    /// Compares adapters by LUID.
    /// </summary>
    public sealed class LuidComparer : IEqualityComparer<AdapterInfo>
    {
        /// <summary>
        /// Determines whether two adapters have the same LUID.
        /// </summary>
        /// <param name="x">The first adapter.</param>
        /// <param name="y">The second adapter.</param>
        public bool Equals(AdapterInfo x, AdapterInfo y)
        {
            return x.AdapterLuid.Equals(y.AdapterLuid);
        }


        /// <summary>
        /// Gets the hash code of the adapter LUID.
        /// </summary>
        /// <param name="obj">The adapter.</param>
        public int GetHashCode(AdapterInfo obj)
        {
            return obj.AdapterLuid.GetHashCode();
        }
    }
}
