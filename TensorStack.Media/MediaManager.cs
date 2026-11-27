using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.Media.Audio;
using TensorStack.Media.Video;

namespace TensorStack.Media
{
    public static class MediaManager
    {
        internal static string FFMpegPath = "ffmpeg.exe";
        internal static string FFProbePath = "ffprobe.exe";
        internal static string DirectoryTemp = "Temp";
        private const int OutputBufferSize = 81920;
        private static readonly TimeSpan BrokenPipeTimeout = TimeSpan.FromSeconds(10);
        private const string OpenCvHardwareTransforms = "OPENCV_VIDEOIO_MSMF_ENABLE_HW_TRANSFORMS";
        private static readonly object _openCvLock = new object();
        private static bool _isOpenCvConfigured;

        /// <summary>
        /// Initializes the MediaManager.
        /// </summary>
        /// <param name="ffmpegPath">The ffmpeg path.</param>
        /// <param name="ffprobePath">The ffprobe path.</param>
        /// <param name="directoryTemp">The temporary directory.</param>
        public static void Initialize(string ffmpegPath = default, string ffprobePath = default, string directoryTemp = default)
        {
            if (!string.IsNullOrEmpty(ffmpegPath))
                FFMpegPath = ffmpegPath;
            if (!string.IsNullOrEmpty(ffprobePath))
                FFProbePath = ffprobePath;
            if (!string.IsNullOrEmpty(directoryTemp))
                DirectoryTemp = directoryTemp;
        }


        /// <summary>
        /// Saves the VideoSequence to file, the audio is written in the same pass.
        /// </summary>
        /// <param name="videoSequence">The video sequence.</param>
        /// <param name="filename">The filename.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task SaveAsync(this VideoSequence videoSequence, string filename, CancellationToken cancellationToken = default)
        {
            var audioFile = default(string);
            try
            {
                // Audio, ffmpeg reads the frames from its input so the audio goes in a temporary file
                if (videoSequence.Audio != null)
                {
                    audioFile = GetTempFileName("wav");
                    await AudioManager.WriteAudioAsync(audioFile, videoSequence.Audio, cancellationToken);
                }

                // Frames
                var videoFrames = videoSequence.Frames
                    .Select((frame, index) => new VideoFrame(index, frame, videoSequence.FrameRate))
                    .ToAsyncEnumerable();
                await VideoFileWriter.WriteAsync(filename, videoFrames, audioSourceFile: audioFile, cancellationToken: cancellationToken);
            }
            finally
            {
                FileHelper.QueueDeleteFile(audioFile);
            }
        }


        /// <summary>
        /// Configures OpenCV, it reads its settings from the environment the first time it is used so this is called before every first use.
        /// </summary>
        internal static void ConfigureOpenCv()
        {
            lock (_openCvLock)
            {
                if (_isOpenCvConfigured)
                    return;

                // Media Foundation hardware transforms make some cameras take many seconds to open
                if (Environment.GetEnvironmentVariable(OpenCvHardwareTransforms) == null)
                    Environment.SetEnvironmentVariable(OpenCvHardwareTransforms, "0");

                _isOpenCvConfigured = true;
            }
        }


        /// <summary>
        /// Executes the FFMPEG executable, errors only are logged.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">ffmpeg failed</exception>
        internal static async Task ExecuteFFMPEGAsync(string arguments, CancellationToken cancellationToken = default)
        {
            using (var process = CreateProcess(FFMpegPath, $"-hide_banner -loglevel error {arguments}"))
            {
                await RunAsync(process, default, cancellationToken);
            }
        }


        /// <summary>
        /// Runs the process to completion, the process is killed if cancelled.
        /// </summary>
        /// <param name="process">The process, not started.</param>
        /// <param name="inputWriter">Writes the standard input, the input is closed when it completes, null for no input.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        internal static async Task RunAsync(Process process, Func<Stream, Task> inputWriter = default, CancellationToken cancellationToken = default)
        {
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.RedirectStandardInput = inputWriter != null;
            process.Start();

            var errorOutput = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                // Input
                if (inputWriter != null)
                {
                    try
                    {
                        using (var inputStream = process.StandardInput.BaseStream)
                        {
                            await inputWriter(inputStream);
                            await inputStream.FlushAsync(cancellationToken);
                        }
                    }
                    catch (IOException)
                    {
                        // A broken pipe because the process failed reports the process error, any other IOException is the writer's
                        if (await HasFailedAsync(process, cancellationToken))
                            ThrowIfFailed(process, await errorOutput);

                        throw;
                    }
                }

                await process.WaitForExitAsync(cancellationToken);
            }
            catch (Exception)
            {
                // Cancelled, or the input writer failed
                TryKill(process);
                throw;
            }

            // Result
            ThrowIfFailed(process, await errorOutput);
        }


        /// <summary>
        /// Runs the process to completion and returns its standard output, the process is killed if cancelled.
        /// </summary>
        /// <param name="process">The process, not started.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        internal static async Task<byte[]> ReadOutputAsync(Process process, CancellationToken cancellationToken = default)
        {
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.Start();

            var errorOutput = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                using (var output = new MemoryStream())
                {
                    await process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
                    await process.WaitForExitAsync(cancellationToken);
                    ThrowIfFailed(process, await errorOutput);
                    return output.ToArray();
                }
            }
            catch (Exception)
            {
                TryKill(process);
                throw;
            }
        }


        /// <summary>
        /// Runs the process to completion and passes its standard output to a reader as it is written, the output is never all in memory.
        /// The process is killed if cancelled.
        /// </summary>
        /// <param name="process">The process, not started.</param>
        /// <param name="outputReader">Reads each part of the standard output, the part is only valid until the reader returns.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        internal static async Task ReadOutputAsync(Process process, Action<ReadOnlyMemory<byte>> outputReader, CancellationToken cancellationToken = default)
        {
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.Start();

            var errorOutput = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var buffer = ArrayPool<byte>.Shared.Rent(OutputBufferSize);
            try
            {
                var output = process.StandardOutput.BaseStream;
                while (true)
                {
                    var count = await output.ReadAsync(buffer, cancellationToken);
                    if (count == 0)
                        break;

                    outputReader(buffer.AsMemory(0, count));
                }

                await process.WaitForExitAsync(cancellationToken);
                ThrowIfFailed(process, await errorOutput);
            }
            catch (Exception)
            {
                TryKill(process);
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }


        /// <summary>
        /// Runs the process to completion and returns its standard output.
        /// </summary>
        /// <param name="process">The process, not started.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        internal static byte[] ReadOutput(Process process)
        {
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.Start();

            var errorOutput = process.StandardError.ReadToEndAsync();
            using (var output = new MemoryStream())
            {
                process.StandardOutput.BaseStream.CopyTo(output);
                process.WaitForExit();
                ThrowIfFailed(process, errorOutput.GetAwaiter().GetResult());
                return output.ToArray();
            }
        }


        /// <summary>
        /// Throws if the process exited with an error.
        /// </summary>
        /// <param name="process">The process.</param>
        /// <param name="error">The error output.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        private static void ThrowIfFailed(Process process, string error)
        {
            if (process.ExitCode != 0)
                throw new Exception($"{Path.GetFileNameWithoutExtension(process.StartInfo.FileName)} failed with exit code {process.ExitCode}: {GetLastLines(error)}");
        }


        /// <summary>
        /// Runs the process to completion.
        /// </summary>
        /// <param name="process">The process, not started.</param>
        /// <param name="inputWriter">Writes the standard input, the input is closed when it completes, null for no input.</param>
        /// <exception cref="System.Exception">The process failed, the message has its error output</exception>
        internal static void Run(Process process, Action<Stream> inputWriter = default)
        {
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.RedirectStandardInput = inputWriter != null;
            process.Start();

            var errorOutput = process.StandardError.ReadToEndAsync();
            try
            {
                // Input
                if (inputWriter != null)
                {
                    try
                    {
                        using (var inputStream = process.StandardInput.BaseStream)
                        {
                            inputWriter(inputStream);
                            inputStream.Flush();
                        }
                    }
                    catch (IOException)
                    {
                        // A broken pipe because the process failed reports the process error, any other IOException is the writer's
                        if (process.WaitForExit(BrokenPipeTimeout) && process.ExitCode != 0)
                            ThrowIfFailed(process, errorOutput.GetAwaiter().GetResult());

                        throw;
                    }
                }

                process.WaitForExit();
            }
            catch (Exception)
            {
                TryKill(process);
                throw;
            }

            // Result
            ThrowIfFailed(process, errorOutput.GetAwaiter().GetResult());
        }


        /// <summary>
        /// Waits a short time for the process to exit after its input broke, true if it exited with an error.
        /// </summary>
        /// <param name="process">The process.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task<bool> HasFailedAsync(Process process, CancellationToken cancellationToken)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(BrokenPipeTimeout);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Still running, the input broke for another reason
                    return false;
                }
            }
            return process.ExitCode != 0;
        }


        /// <summary>
        /// Creates the process.
        /// </summary>
        /// <param name="executable">The executable.</param>
        /// <param name="arguments">The arguments.</param>
        internal static Process CreateProcess(string executable, string arguments)
        {
            var process = new Process();
            process.StartInfo.FileName = executable;
            process.StartInfo.Arguments = arguments;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            return process;
        }


        /// <summary>
        /// Gets a random filename in the temporary directory.
        /// </summary>
        /// <param name="extension">The extension, or a filename to take the extension from.</param>
        internal static string GetTempFileName(string extension)
        {
            return FileHelper.RandomFileName(DirectoryTemp, extension);
        }


        /// <summary>
        /// Kills the process and its children, ignoring a process that already exited.
        /// </summary>
        /// <param name="process">The process.</param>
        private static void TryKill(Process process)
        {
            try
            {
                if (process.HasExited)
                    return;

                // Wait for the exit so the output file is released
                process.Kill(true);
                process.WaitForExit(5000);
            }
            catch (InvalidOperationException) { }
        }


        /// <summary>
        /// Gets the last lines of the error output.
        /// </summary>
        /// <param name="error">The error output.</param>
        private static string GetLastLines(string error)
        {
            var lines = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return lines.Length == 0 ? "no error output" : string.Join(" ", lines.TakeLast(3));
        }
    }
}
