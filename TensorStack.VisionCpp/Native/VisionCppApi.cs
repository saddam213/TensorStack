using System.Runtime.InteropServices;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// P/Invoke bindings for the vision.cpp C API (src/visp/c-api.cpp).
    /// </summary>
    internal static unsafe partial class VisionCppApi
    {
        public const string LibraryVersion = "0.3.0"; // https://github.com/Acly/vision.cpp/blob/v0.3.0/src/visp/c-api.cpp
        internal const string LibraryName = "visioncpp";
        internal const int BackendTypeCpu = 1;
        internal const int BackendTypeVulkan = 258;
        internal const int ImageFormatRgb = 3;
        internal const int ImageFormatAlpha = 4;

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_get_last_error))]
        internal static partial byte* visp_get_last_error();

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_image_destroy))]
        internal static partial void visp_image_destroy(nint image);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_backend_load_all), StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int visp_backend_load_all(string directory);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_device_init))]
        internal static partial int visp_device_init(int type, out nint device);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_device_destroy))]
        internal static partial void visp_device_destroy(nint device);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_device_description))]
        internal static partial byte* visp_device_description(nint device);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_model_load), StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int visp_model_load(string path, nint device, int family, out nint model);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_model_destroy))]
        internal static partial void visp_model_destroy(nint model, int family);

        [LibraryImport(LibraryName, EntryPoint = nameof(visp_model_compute))]
        internal static partial int visp_model_compute(nint model, int family, visp_image_view* inputs, int inputCount, int* args, int argCount, visp_image_view* outputImage, out nint outputData);

        [StructLayout(LayoutKind.Sequential)]
        internal struct visp_image_view
        {
            public int width;
            public int height;
            public int stride;
            public int format;
            public void* data;
        }
    }
}
