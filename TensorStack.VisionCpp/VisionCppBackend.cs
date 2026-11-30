using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Common;
using TensorStack.Common.Pipeline;
using TensorStack.VisionCpp.Common;
using TensorStack.VisionCpp.Native;

namespace TensorStack.VisionCpp
{
    /// <summary>
    /// Install/Manage the Vision.cpp environment (vision.cpp and ncnn)
    /// </summary>
    public class VisionCppBackend : Backend, IVendorBackend
    {
        private ILogger _logger;
        private BackendInfo _backendInfo;

        /// <summary>
        /// Initializes a new instance of the <see cref="VisionCppBackend"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logger">The logger.</param>
        public VisionCppBackend(BackendConfig config, IProgress<PipelineProgress> progressCallback = null, ILogger logger = default)
            : base(config, progressCallback) => Initialize(logger);

        /// <summary>
        /// Initializes a new instance of the <see cref="VisionCppBackend"/> class.
        /// </summary>
        /// <param name="vendor">The vendor.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logger">The logger.</param>
        public VisionCppBackend(VendorType vendor, IProgress<PipelineProgress> progressCallback = null, ILogger logger = default)
            : base(vendor, progressCallback) => Initialize(logger);

        /// <summary>
        /// Initializes the backend.
        /// </summary>
        /// <param name="logger">The logger.</param>
        protected void Initialize(ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Gets the backend.
        /// </summary>
        public override BackendType Type => BackendType.VisionCpp;

        /// <summary>
        /// Gets the native library and device information, available once loaded.
        /// </summary>
        public BackendInfo BackendInfo => _backendInfo;


        /// <summary>
        /// Checks if a environment exists
        /// </summary>
        /// <returns><c>true</c> if exists, <c>false</c> otherwise.</returns>
        public override bool Exists()
        {
            return Directory.Exists(GetDirectory());
        }


        /// <summary>
        /// Delete an environment
        /// </summary>
        /// <returns><c>true</c> if deleted, <c>false</c> otherwise.</returns>
        public override Task<bool> DeleteAsync()
        {
            if (!Exists())
                return Task.FromResult(false);

            FileHelper.DeleteDirectory(GetDirectory());
            return Task.FromResult(true);
        }


        /// <summary>
        /// Load an existing environment.
        /// </summary>
        /// <returns><c>true</c> if loaded, <c>false</c> otherwise.</returns>
        public override Task<bool> LoadAsync()
        {
            try
            {
                return Task.FromResult(NativeLibraries.LoadNativeLibrary(out _backendInfo, GetDirectory()));
            }
            catch (Exception)
            {
                return Task.FromResult(false);
            }
        }


        /// <summary>
        /// Sets the Vulkan device the vision.cpp models use, call it once loaded and before the first model loads, CPU models included.
        /// The vision.cpp backends load once per process, so a GPU model loaded after a CPU model can only use this device.
        /// </summary>
        /// <param name="deviceIndex">Index of the Vulkan device, -1 for none.</param>
        public void SetVulkanDevice(int deviceIndex)
        {
            NativeLibraries.SetVulkanDevice(deviceIndex);
        }


        /// <summary>
        /// Setup the Environment.
        /// </summary>
        /// <param name="status">The status.</param>
        /// <returns><c>true</c> if created/updated, <c>false</c> otherwise.</returns>
        public override Task<bool> SetupAsync(BackendStatus status)
        {
            return Task.Run(() => SetupInternalAsync(status));
        }


        /// <summary>
        /// Gets the default vendor configuration.
        /// </summary>
        /// <param name="vendor">The vendor.</param>
        /// <returns>EnvironmentConfig.</returns>
        protected override BackendConfig GetVendorConfig(VendorType vendor)
        {
            return GetConfig(vendor);
        }


        /// <summary>
        /// Logs the progress message.
        /// </summary>
        /// <param name="message">The message.</param>
        protected override void LogProgress(string message)
        {
            _logger?.LogInformation("[VisionCppBackend] {Message}", message);
            LogProgress(new PipelineProgress { Key = "Initialize", Message = message });
        }


        /// <summary>
        /// Setup the Environment.
        /// </summary>
        /// <param name="status">The status.</param>
        /// <returns>A Task&lt;System.Boolean&gt; representing the asynchronous operation.</returns>
        private async Task<bool> SetupInternalAsync(BackendStatus status)
        {
            if (status == BackendStatus.Load)
                return Exists();

            var directory = GetDirectory();
            var tempDirectory = Path.Combine(directory, "temp");
            try
            {
                if (status == BackendStatus.Update || status == BackendStatus.Reinstall)
                {
                    LogProgress("Uninstall Environment...");
                    FileHelper.DeleteDirectory(directory);
                    LogProgress("Environment Uninstalled.");
                }

                if (IsInstalled(directory))
                {
                    LogProgress("Environment Already Installed.");
                    return true;
                }

                Directory.CreateDirectory(tempDirectory);

                LogProgress("Download Environment...");
                var files = Array.ConvertAll(Config.Requirements, x => new FileDownload(x, Path.Combine(tempDirectory, Path.GetFileName(x))));
                await DownloadAsync(files);
                LogProgress("Download Environment Complete.");

                LogProgress("Installing Environment...");
                foreach (var file in files)
                {
                    var archiveFile = Path.Combine(tempDirectory, Path.GetFileName(file.Url));
                    if (!File.Exists(archiveFile))
                        continue;

                    LogProgress($"Unpacking {Path.GetFileName(archiveFile)}...");
                    var unpackDirectory = Path.Combine(tempDirectory, Path.GetFileNameWithoutExtension(archiveFile));
                    await Task.Run(() => ZipFile.ExtractToDirectory(archiveFile, unpackDirectory, overwriteFiles: true));
                    InstallLibraries(unpackDirectory, directory);
                }

                if (!IsInstalled(directory))
                {
                    LogProgress("Environment Install Failed.");
                    FileHelper.DeleteDirectory(directory);
                    return false;
                }

                LogProgress("Environment Install Complete.");
                return true;
            }
            finally
            {
                FileHelper.DeleteDirectory(tempDirectory);
            }
        }


        /// <summary>
        /// Copies the x64 runtime libraries of an unpacked release into the environment directory.
        /// </summary>
        /// <param name="unpackDirectory">The unpack directory.</param>
        /// <param name="environmentDirectory">The environment directory.</param>
        private static void InstallLibraries(string unpackDirectory, string environmentDirectory)
        {
            var separator = Path.DirectorySeparatorChar;
            var visionCppLibrary = Directory.EnumerateFiles(unpackDirectory, $"{VisionCppApi.LibraryName}.dll", SearchOption.AllDirectories).FirstOrDefault();
            if (visionCppLibrary != null)
            {
                foreach (var library in Directory.EnumerateFiles(Path.GetDirectoryName(visionCppLibrary), "*.dll"))
                {
                    File.Copy(library, Path.Combine(environmentDirectory, Path.GetFileName(library)), true);
                }
            }

            var ncnnLibrary = Directory.EnumerateFiles(unpackDirectory, $"{NcnnApi.LibraryName}.dll", SearchOption.AllDirectories)
                .FirstOrDefault(x => x.Contains($"{separator}x64{separator}", StringComparison.OrdinalIgnoreCase));
            if (ncnnLibrary != null)
                File.Copy(ncnnLibrary, Path.Combine(environmentDirectory, Path.GetFileName(ncnnLibrary)), true);
        }


        /// <summary>
        /// Determines whether both native libraries are installed.
        /// </summary>
        /// <param name="directory">The directory.</param>
        /// <returns><c>true</c> if installed; otherwise, <c>false</c>.</returns>
        private static bool IsInstalled(string directory)
        {
            return File.Exists(Path.Combine(directory, $"{NcnnApi.LibraryName}.dll"))
                && File.Exists(Path.Combine(directory, $"{VisionCppApi.LibraryName}.dll"));
        }


        /// <summary>
        /// Gets the Vendor default configuration, both libraries run on Vulkan or CPU for every vendor.
        /// </summary>
        /// <param name="vendor">The vendor.</param>
        public static BackendConfig GetConfig(VendorType vendor)
        {
            return new BackendConfig
            {
                Name = "vulkan",
                Version = "1",
                Directory = "VisionCpp",
                Requirements =
                [
                    "https://github.com/Acly/vision.cpp/releases/download/v0.3.0/visioncpp-windows-x64-0.3.0.zip",
                    "https://github.com/Tencent/ncnn/releases/download/20261020/ncnn-20261020-windows-vs2022-shared.zip"
                ]
            };
        }
    }
}
