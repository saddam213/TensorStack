using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Common;
using TensorStack.Common.Pipeline;
using TensorStack.FastFlowLM.Native;

namespace TensorStack.FastFlowLM
{
    /// <summary>
    /// Installs the FastFlowLM runtime into its environment folder
    /// </summary>
    public class FastFlowLMBackend : Backend, IVendorBackend
    {
        private ILogger _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMBackend"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMBackend(BackendConfig config, IProgress<PipelineProgress> progressCallback = null, ILogger logger = default)
            : base(config, progressCallback) => Initialize(logger);

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMBackend"/> class.
        /// </summary>
        /// <param name="vendor">The vendor.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMBackend(VendorType vendor, IProgress<PipelineProgress> progressCallback = null, ILogger logger = default)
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
        public override BackendType Type => BackendType.FastFlowLM;


        /// <summary>
        /// Checks if the environment exists
        /// </summary>
        /// <returns><c>true</c> if exists, <c>false</c> otherwise.</returns>
        public override bool Exists()
        {
            return File.Exists(Path.Combine(GetDirectory(), NativeApi.Library));
        }


        /// <summary>
        /// Delete the environment
        /// </summary>
        /// <returns><c>true</c> if deleted, <c>false</c> otherwise.</returns>
        public override Task<bool> DeleteAsync()
        {
            if (!Directory.Exists(GetDirectory()))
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
            return Task.FromResult(Exists());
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
            _logger?.LogInformation(message);
            LogProgress(new PipelineProgress { Key = "Initialize", Message = message });
        }


        /// <summary>
        /// Setup the Environment.
        /// </summary>
        /// <param name="status">The status.</param>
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

                if (Exists())
                {
                    LogProgress("Environment Already Installed.");
                    return true;
                }

                Directory.CreateDirectory(tempDirectory);
                LogProgress("Download Environment...");
                var downloads = Config.Requirements.Select(x => new FileDownload(x, Path.Combine(tempDirectory, Path.GetFileName(x)))).ToArray();
                await DownloadAsync(downloads);
                LogProgress("Download Environment Complete.");

                LogProgress("Installing Environment...");
                foreach (var download in downloads)
                {
                    LogProgress($"Unpacking {Path.GetFileName(download.Destination)}...");
                    ZipFile.ExtractToDirectory(download.Destination, directory, true);
                    FileHelper.DeleteFile(download.Destination);
                }

                if (File.Exists(Path.Combine(directory, "model_list.json")))
                    await InstallLibraryAsync(directory);

                if (!Exists())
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
        /// Adds the flmapi library to the runtime, a library that came with the runtime is kept.
        /// </summary>
        /// <param name="directory">The runtime directory.</param>
        private static async Task InstallLibraryAsync(string directory)
        {
            var libraryFile = Path.Combine(directory, NativeApi.Library);
            if (File.Exists(libraryFile))
                return;

            using (var resource = typeof(NativeApi).Assembly.GetManifestResourceStream(NativeApi.Library))
            using (var library = File.Create(libraryFile))
            {
                await resource.CopyToAsync(library);
            }
        }


        /// <summary>
        /// Gets the Vendor default configuration, FastFlowLM runs on AMD XDNA2 NPUs only.
        /// </summary>
        /// <param name="vendor">The vendor.</param>
        public static BackendConfig GetConfig(VendorType vendor)
        {
            return new BackendConfig
            {
                Name = "npu",
                Version = "10161",
                Directory = "FastFlowLM",
                Requirements =
                [
                    "https://github.com/ROCm/FastFlowLM/releases/download/v1.0.16/fastflowlm_1.0.16_windows_amd64.zip"
                ]
            };
        }
    }
}
