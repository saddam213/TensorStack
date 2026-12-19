using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Common;
using TensorStack.Common.Pipeline;
using TensorStack.FastFlowLM.Native;

namespace TensorStack.FastFlowLM
{
    /// <summary>
    /// Installs the FastFlowLM runtime into its environment folder and adds StrixFlow.dll to it.
    /// </summary>
    public sealed class FastFlowLMBackend : Backend, IVendorBackend
    {
        private const string InstallMutex = "Local\\TensorStack.FastFlowLM.Install";
        private const string LegacyLibrary = "flmapi.dll";
        private const string RuntimeFile = "model_list.json";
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
        private void Initialize(ILogger logger)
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
            return File.Exists(Path.Combine(GetDirectory(), NativeApi.LibraryFile));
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
        /// Load an existing environment: the library of this assembly is added to an installed runtime first, so a
        /// newer package replaces the library an earlier one installed, and a runtime without it gets it without a
        /// download.
        /// </summary>
        /// <returns><c>true</c> if loaded, <c>false</c> otherwise.</returns>
        public override Task<bool> LoadAsync()
        {
            return Task.Run(() => WithInstallLock(() => AddLibrary(GetDirectory())));
        }


        /// <summary>
        /// Setup the Environment.
        /// </summary>
        /// <param name="status">The status.</param>
        /// <returns><c>true</c> if created/updated, <c>false</c> otherwise.</returns>
        public override Task<bool> SetupAsync(BackendStatus status)
        {
            return Task.Run(() => WithInstallLock(() => SetupInternal(status)));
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
        /// Setup the Environment, inside the install lock: the runtime is downloaded only when it is not installed, and
        /// the library of this assembly is added to it either way.
        /// </summary>
        /// <param name="status">The status.</param>
        private bool SetupInternal(BackendStatus status)
        {
            var directory = GetDirectory();
            if (status == BackendStatus.Load)
                return AddLibrary(directory);

            var tempDirectory = Path.Combine(directory, "temp");
            try
            {
                if (status == BackendStatus.Update || status == BackendStatus.Reinstall)
                {
                    LogProgress("Uninstall Environment...");
                    FileHelper.DeleteDirectory(directory);
                    LogProgress("Environment Uninstalled.");
                }

                // Installed runtime: the library of this assembly replaces that of another build, or is added
                if (IsRuntimeInstalled(directory))
                {
                    var isAdded = AddLibrary(directory);
                    LogProgress("Environment Already Installed.");
                    return isAdded;
                }

                // Download
                Directory.CreateDirectory(tempDirectory);
                LogProgress("Download Environment...");
                var downloads = Config.Requirements.Select(x => new FileDownload(x, Path.Combine(tempDirectory, Path.GetFileName(x)))).ToArray();
                DownloadAsync(downloads).GetAwaiter().GetResult();
                LogProgress("Download Environment Complete.");

                // Install
                LogProgress("Installing Environment...");
                foreach (var download in downloads)
                {
                    LogProgress($"Unpacking {Path.GetFileName(download.Destination)}...");
                    ZipFile.ExtractToDirectory(download.Destination, directory, true);
                    FileHelper.DeleteFile(download.Destination);
                }

                if (!AddLibrary(directory))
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
        /// Runs an install step while holding the install lock all processes share, so hosts that start together take
        /// turns: one downloads and installs, the others then find the runtime installed. The lock is taken and released
        /// on the calling thread, the step runs synchronously.
        /// </summary>
        /// <param name="step">The install step.</param>
        private static bool WithInstallLock(Func<bool> step)
        {
            using (var mutex = new Mutex(false, InstallMutex))
            {
                var isOwner = false;
                try
                {
                    try
                    {
                        isOwner = mutex.WaitOne();
                    }
                    catch (AbandonedMutexException)
                    {
                        isOwner = true;
                    }

                    return step();
                }
                finally
                {
                    if (isOwner)
                        mutex.ReleaseMutex();
                }
            }
        }


        /// <summary>
        /// Whether the FastFlowLM runtime is installed in the directory (its model list is there), with or without the
        /// StrixFlow library.
        /// </summary>
        /// <param name="directory">The runtime directory.</param>
        private static bool IsRuntimeInstalled(string directory)
        {
            return File.Exists(Path.Combine(directory, RuntimeFile));
        }


        /// <summary>
        /// Adds the StrixFlow library of this assembly, with the NPU kernels of the image, music and video models inside,
        /// to an installed runtime. Call inside the install lock.
        /// </summary>
        /// <param name="directory">The runtime directory.</param>
        /// <returns><c>true</c> when the runtime has the library now.</returns>
        private bool AddLibrary(string directory)
        {
            if (IsRuntimeInstalled(directory))
                CopyLibrary(directory);

            return Exists();
        }


        /// <summary>
        /// Adds the StrixFlow library to the runtime. The native calls of this assembly are made for its own library,
        /// so a library of another build that came with the runtime or an earlier install is replaced, and the library's
        /// former name (flmapi.dll) is removed.
        /// </summary>
        /// <param name="directory">The runtime directory.</param>
        private static void CopyLibrary(string directory)
        {
            FileHelper.DeleteFile(Path.Combine(directory, LegacyLibrary));
            var libraryFile = Path.Combine(directory, NativeApi.LibraryFile);
            using (var resource = typeof(NativeApi).Assembly.GetManifestResourceStream(NativeApi.LibraryFile))
            {
                if (IsSameFile(resource, libraryFile))
                    return;

                resource.Position = 0;
                using (var file = File.Create(libraryFile))
                {
                    resource.CopyTo(file);
                }
            }
        }


        /// <summary>
        /// Whether a file holds exactly the bytes of a stream, compared a block at a time (the library is about 90 MB).
        /// </summary>
        /// <param name="stream">The stream, at its start.</param>
        /// <param name="filename">The file.</param>
        private static bool IsSameFile(Stream stream, string filename)
        {
            var file = new FileInfo(filename);
            if (!file.Exists || file.Length != stream.Length)
                return false;

            var expected = new byte[1 << 20];
            var actual = new byte[1 << 20];
            using (var fileStream = file.OpenRead())
            {
                int count;
                while ((count = stream.Read(expected, 0, expected.Length)) > 0)
                {
                    fileStream.ReadExactly(actual, 0, count);
                    if (!expected.AsSpan(0, count).SequenceEqual(actual.AsSpan(0, count)))
                        return false;
                }
            }

            return true;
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
                    $"https://github.com/ROCm/FastFlowLM/releases/download/v{NativeApi.UpstreamVersion}/fastflowlm_{NativeApi.UpstreamVersion}_windows_amd64.zip"
                ]
            };
        }
    }
}
