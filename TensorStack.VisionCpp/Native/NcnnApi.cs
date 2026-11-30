using System.Runtime.InteropServices;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// P/Invoke bindings for the ncnn C API (c_api.h).
    /// </summary>
    internal static unsafe partial class NcnnApi
    {
        public const string LibraryVersion = "20261020"; // https://github.com/Tencent/ncnn/blob/20261020/src/c_api.h
        internal const string LibraryName = "ncnn";

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_version))]
        internal static partial byte* ncnn_version();

        [LibraryImport(LibraryName, EntryPoint = "?get_gpu_count@ncnn@@YAHXZ")]
        internal static partial int ncnn_get_gpu_count();

        [LibraryImport(LibraryName, EntryPoint = "?get_gpu_info@ncnn@@YAAEBVGpuInfo@1@H@Z")]
        internal static partial nint ncnn_get_gpu_info(int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = "?device_name@GpuInfo@ncnn@@QEBAPEBDXZ")]
        internal static partial byte* ncnn_gpu_info_device_name(nint gpuInfo);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_create))]
        internal static partial nint ncnn_option_create();

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_destroy))]
        internal static partial void ncnn_option_destroy(nint option);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_set_num_threads))]
        internal static partial void ncnn_option_set_num_threads(nint option, int threads);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_set_use_vulkan_compute))]
        internal static partial void ncnn_option_set_use_vulkan_compute(nint option, int enabled);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_set_use_fp16_packed))]
        internal static partial void ncnn_option_set_use_fp16_packed(nint option, int enabled);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_set_use_fp16_storage))]
        internal static partial void ncnn_option_set_use_fp16_storage(nint option, int enabled);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_option_set_use_fp16_arithmetic))]
        internal static partial void ncnn_option_set_use_fp16_arithmetic(nint option, int enabled);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_create))]
        internal static partial nint ncnn_net_create();

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_destroy))]
        internal static partial void ncnn_net_destroy(nint net);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_set_option))]
        internal static partial void ncnn_net_set_option(nint net, nint option);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_set_vulkan_device))]
        internal static partial void ncnn_net_set_vulkan_device(nint net, int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_load_param_w), StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int ncnn_net_load_param_w(nint net, string path);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_net_load_model_w), StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int ncnn_net_load_model_w(nint net, string path);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_extractor_create))]
        internal static partial nint ncnn_extractor_create(nint net);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_extractor_destroy))]
        internal static partial void ncnn_extractor_destroy(nint extractor);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_extractor_input), StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int ncnn_extractor_input(nint extractor, string name, nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_extractor_extract), StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int ncnn_extractor_extract(nint extractor, string name, out nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_create_external_1d))]
        internal static partial nint ncnn_mat_create_external_1d(int w, void* data, nint allocator);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_create_external_3d))]
        internal static partial nint ncnn_mat_create_external_3d(int w, int h, int c, void* data, nint allocator);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_destroy))]
        internal static partial void ncnn_mat_destroy(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_dims))]
        internal static partial int ncnn_mat_get_dims(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_w))]
        internal static partial int ncnn_mat_get_w(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_h))]
        internal static partial int ncnn_mat_get_h(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_c))]
        internal static partial int ncnn_mat_get_c(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_cstep))]
        internal static partial nuint ncnn_mat_get_cstep(nint mat);

        [LibraryImport(LibraryName, EntryPoint = nameof(ncnn_mat_get_data))]
        internal static partial void* ncnn_mat_get_data(nint mat);
    }
}
