using System.Collections.Generic;
using TensorStack.Common.Hardware;

namespace TensorStack.LlamaCpp.Common
{
    public sealed record BackendInfo
    {
        public string Version { get; init; }
        public string Commit { get; init; }
        public string SystemInfo { get; init; }
        public IReadOnlyList<BackendDevice> Devices { get; init; }
    }
}
