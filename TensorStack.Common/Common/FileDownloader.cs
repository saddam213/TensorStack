using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace TensorStack.Common.Common
{
    /// <summary>
    /// Generic multi-file HTTP downloader with per-file and total progress.
    /// Files download to a temporary file first, so an interrupted download resumes from where it stopped.
    /// </summary>
    public static class FileDownloader
    {
        private const int BufferSize = 1024 * 1024;
        private const long ReportInterval = 1024 * 1024;
        private const string TempExtension = ".download";
        private const int DiskFullResult = unchecked((int)0x80070070);
        private static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Downloads the files.
        /// </summary>
        /// <param name="files">The files to download.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task DownloadAsync(FileDownload[] files, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            using (var httpClient = new HttpClient())
            {
                await DownloadAsync(httpClient, files, progressCallback, cancellationToken);
            }
        }


        /// <summary>
        /// Downloads the files.
        /// </summary>
        /// <param name="httpClient">The HTTP client.</param>
        /// <param name="files">The files to download.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task DownloadAsync(HttpClient httpClient, FileDownload[] files, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            // File Sizes
            var totalSize = 0L;
            var fileSizes = new long[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                fileSizes[i] = await GetFileSizeAsync(httpClient, files[i].Url, cancellationToken);
                totalSize += fileSizes[i];
            }
            EnsureDiskSpace(files, fileSizes);

            // Download
            var totalCompleted = 0L;
            var transferredBytes = 0L;
            var buffer = new byte[BufferSize];
            var speedSamples = new Queue<(long Timestamp, long TotalBytes)>();
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                var fileSize = fileSizes[i];
                var tempFile = $"{file.Destination}{TempExtension}";
                var directory = Path.GetDirectoryName(file.Destination);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                // Resume
                var fileBytes = File.Exists(tempFile) ? new FileInfo(tempFile).Length : 0L;
                using (var response = await GetResponseAsync(httpClient, file.Url, fileBytes, cancellationToken))
                {
                    // Server ignored the range, restart the file
                    if (response.StatusCode != HttpStatusCode.PartialContent)
                        fileBytes = 0;

                    // Header size may differ from HEAD size (e.g. redirect without Content-Length)
                    var responseSize = response.Content.Headers.ContentLength ?? 0;
                    if (responseSize > 0 && fileBytes + responseSize != fileSize)
                    {
                        totalSize += fileBytes + responseSize - fileSize;
                        fileSize = fileBytes + responseSize;
                    }

                    var lastReport = fileBytes;
                    var fileMode = fileBytes > 0 ? FileMode.Append : FileMode.Create;
                    await using (var inputStream = await response.Content.ReadAsStreamAsync(cancellationToken))
                    await using (var outputStream = new FileStream(tempFile, fileMode, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
                    {
                        Report(progressCallback, speedSamples, file, fileBytes, fileSize, totalCompleted + fileBytes, totalSize, transferredBytes);
                        int bytesRead;
                        while ((bytesRead = await inputStream.ReadAsync(buffer, cancellationToken)) > 0)
                        {
                            await outputStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                            fileBytes += bytesRead;
                            transferredBytes += bytesRead;
                            if (fileBytes - lastReport >= ReportInterval)
                            {
                                lastReport = fileBytes;
                                Report(progressCallback, speedSamples, file, fileBytes, fileSize, totalCompleted + fileBytes, totalSize, transferredBytes);
                            }
                        }
                    }
                }

                // Incomplete, keep the temp file to resume
                if (fileSize > 0 && fileBytes < fileSize)
                    throw new IOException($"Download incomplete, received {fileBytes} of {fileSize} bytes, {file.Url}");

                // File Complete
                File.Move(tempFile, file.Destination, true);
                if (fileSize == 0)
                {
                    totalSize += fileBytes;
                    fileSize = fileBytes;
                }
                totalCompleted += fileBytes;
                Report(progressCallback, speedSamples, file, fileBytes, fileSize, totalCompleted, totalSize, transferredBytes);
            }
        }


        /// <summary>
        /// Throws an <see cref="IOException"/> with the disk full HResult, the one a full disk gives during the download, when a drive has less
        /// free space than the files still to download to it need. Files of unknown size and drives whose free space can not be read are not checked.
        /// </summary>
        /// <param name="files">The files to download.</param>
        /// <param name="fileSizes">The file sizes, 0 when unknown.</param>
        private static void EnsureDiskSpace(FileDownload[] files, long[] fileSizes)
        {
            var requiredSpace = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                var root = Path.GetPathRoot(Path.GetFullPath(files[i].Destination));
                if (string.IsNullOrEmpty(root))
                    continue;

                var tempFile = $"{files[i].Destination}{TempExtension}";
                var downloadedSize = File.Exists(tempFile) ? new FileInfo(tempFile).Length : 0L;
                requiredSpace[root] = requiredSpace.GetValueOrDefault(root) + Math.Max(0, fileSizes[i] - downloadedSize);
            }

            foreach (var drive in requiredSpace)
            {
                var freeSpace = GetFreeSpace(drive.Key);
                if (freeSpace >= 0 && freeSpace < drive.Value)
                    throw new IOException($"Not enough disk space on {drive.Key}, {drive.Value} bytes required, {freeSpace} bytes free", DiskFullResult);
            }
        }


        /// <summary>
        /// Gets the free space of a drive, -1 when it can not be read.
        /// </summary>
        /// <param name="root">The drive root.</param>
        private static long GetFreeSpace(string root)
        {
            try
            {
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                return -1;
            }
        }


        /// <summary>
        /// Gets the download response, requesting the remainder of the file when resuming.
        /// </summary>
        /// <param name="httpClient">The HTTP client.</param>
        /// <param name="url">The URL.</param>
        /// <param name="offset">The bytes already downloaded.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task<HttpResponseMessage> GetResponseAsync(HttpClient httpClient, string url, long offset, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (offset > 0)
                    request.Headers.Range = new RangeHeaderValue(offset, null);

                var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                // Range not satisfiable, the partial file is invalid, restart from the beginning
                if (offset > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    response.Dispose();
                    return await GetResponseAsync(httpClient, url, 0, cancellationToken);
                }

                try
                {
                    response.EnsureSuccessStatusCode();
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
                return response;
            }
        }


        /// <summary>
        /// Gets the file size from the response headers, 0 if unknown.
        /// </summary>
        /// <param name="httpClient">The HTTP client.</param>
        /// <param name="url">The URL.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task<long> GetFileSizeAsync(HttpClient httpClient, string url, CancellationToken cancellationToken)
        {
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Head, url))
                using (var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    if (!response.IsSuccessStatusCode)
                        return 0;

                    return response.Content.Headers.ContentLength ?? 0;
                }
            }
            catch (HttpRequestException)
            {
                return 0;
            }
        }


        /// <summary>
        /// Reports the progress.
        /// </summary>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="speedSamples">The speed samples.</param>
        /// <param name="file">The file.</param>
        /// <param name="fileBytes">The file bytes downloaded.</param>
        /// <param name="fileSize">The file size.</param>
        /// <param name="totalBytes">The total bytes downloaded.</param>
        /// <param name="totalSize">The total size.</param>
        /// <param name="transferredBytes">The bytes transferred this session, excludes resumed bytes.</param>
        private static void Report(IProgress<FileDownloadProgress> progressCallback, Queue<(long Timestamp, long TotalBytes)> speedSamples, FileDownload file, long fileBytes, long fileSize, long totalBytes, long totalSize, long transferredBytes)
        {
            if (progressCallback == null)
                return;

            progressCallback.Report(new FileDownloadProgress
            {
                Url = file.Url,
                FileName = Path.GetFileName(file.Destination),
                FileBytes = fileBytes,
                FileSize = fileSize,
                TotalBytes = totalBytes,
                TotalSize = totalSize,
                BytesSec = GetBytesPerSecond(speedSamples, transferredBytes)
            });
        }


        /// <summary>
        /// Adds a sample and gets the download speed over the sample window.
        /// </summary>
        /// <param name="speedSamples">The speed samples.</param>
        /// <param name="transferredBytes">The bytes transferred this session.</param>
        private static float GetBytesPerSecond(Queue<(long Timestamp, long TotalBytes)> speedSamples, long transferredBytes)
        {
            // Sample
            var timestamp = Stopwatch.GetTimestamp();
            speedSamples.Enqueue((timestamp, transferredBytes));

            // Keep at least two samples so slow downloads still report a speed
            while (speedSamples.Count > 2 && Stopwatch.GetElapsedTime(speedSamples.Peek().Timestamp, timestamp) > SpeedWindow)
                speedSamples.Dequeue();

            if (speedSamples.Count < 2)
                return 0;

            // Speed
            var oldest = speedSamples.Peek();
            var elapsedSeconds = Stopwatch.GetElapsedTime(oldest.Timestamp, timestamp).TotalSeconds;
            if (elapsedSeconds <= 0)
                return 0;

            return (float)((transferredBytes - oldest.TotalBytes) / elapsedSeconds);
        }
    }


    public sealed record FileDownload
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FileDownload"/> class.
        /// </summary>
        /// <param name="url">The source URL.</param>
        /// <param name="destination">The destination file.</param>
        public FileDownload(string url, string destination)
        {
            Url = url;
            Destination = destination;
        }

        public string Url { get; init; }
        public string Destination { get; init; }
    }


    public sealed record FileDownloadProgress
    {
        public string Url { get; init; }
        public string FileName { get; init; }
        public long FileBytes { get; init; }
        public long FileSize { get; init; }
        public long TotalBytes { get; init; }
        public long TotalSize { get; init; }
        public float BytesSec { get; init; }
        public int FileKB => (int)(FileBytes / 1024);
        public int FileSizeKB => (int)(FileSize / 1024);
        public int TotalKB => (int)(TotalBytes / 1024);
        public int TotalSizeKB => (int)(TotalSize / 1024);
        public float KBSec => BytesSec / 1024f;
        public double FileProgress => FileSize > 0 ? FileBytes * 100.0 / FileSize : 0;
        public double TotalProgress => TotalSize > 0 ? TotalBytes * 100.0 / TotalSize : 0;
    }
}
