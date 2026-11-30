using TensorStack.Common.Hardware;
namespace TensorStack.VisionCpp.Common
{
    public sealed record BackendInfo
    {
        public BackendDevice[] Devices { get; init; }
        public string NcnnVersion { get; init; }
        public string VisionCppVersion { get; init; }
    }
}
