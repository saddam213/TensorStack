// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Globalization;

namespace TensorStack.Common.Hardware
{
    /// <summary>
    /// A PCI device address, bus, device and function, the domain is not compared as Windows reports none.
    /// </summary>
    public sealed record HardwareAddress
    {
        public int Bus { get; init; }
        public int Device { get; init; }
        public int Function { get; init; }


        /// <summary>
        /// Parses a PCI address (domain:bus:device.function in hex, e.g. 0000:21:00.0), null when it is missing or invalid.
        /// </summary>
        /// <param name="pciAddress">The PCI address.</param>
        public static HardwareAddress Parse(string pciAddress)
        {
            var parts = pciAddress?.Split(':');
            if (parts is null || parts.Length < 3)
                return null;

            var deviceParts = parts[2].Split('.');
            if (deviceParts.Length != 2)
                return null;

            if (!int.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bus)
                || !int.TryParse(deviceParts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var device)
                || !int.TryParse(deviceParts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var function))
                return null;

            return new HardwareAddress { Bus = bus, Device = device, Function = function };
        }


        /// <summary>
        /// Gets the address as bus:device.function in hex.
        /// </summary>
        public override string ToString()
        {
            return $"{Bus:x2}:{Device:x2}.{Function:x}";
        }
    }
}
