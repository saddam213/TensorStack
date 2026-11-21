using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Common;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// Service for handling the download of models and other dependancies
    /// </summary>
    /// <seealso cref="Amuserv.Common.Services.IDownloadService" />
    public sealed class DownloadService
    {
        private readonly IHttpService _httpService;

        public DownloadService(IHttpService httpService)
        {
            _httpService = httpService;
        }

        /// <summary>
        /// Download as an asynchronous operation.
        /// </summary>
        /// <param name="fileUrl">The file URL.</param>
        /// <param name="outputFilename">The output filename.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        public async Task DownloadAsync(string fileUrl, string outputFilename, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            var fileDownload = new FileDownloadResult
            {
                Url = fileUrl,
                FileName = outputFilename,
                Exists = File.Exists(outputFilename)
            };

            if (fileDownload.Exists)
                return;

            await DownloadAsync([fileDownload], _httpService.Client, progressCallback, cancellationToken);
        }


        /// <summary>
        /// Downloads the files from a list of repository links, folder mapping by common prefix.
        /// </summary>
        /// <param name="repositoryFiles">The repository file urls.</param>
        /// <param name="outputDirectory">The output directory.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        /// <exception cref="System.Exception">Queried file headers returned 0 bytes</exception>
        /// <exception cref="System.Exception">Model download failed: {ex.Message}</exception>
        public async Task DownloadAsync(List<string> repositoryFiles, string outputDirectory, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            var downloadFiles = GetFileMapping(repositoryFiles, outputDirectory);
            if (downloadFiles.All(x => x.Exists))
                return;

            var remainingFiles = downloadFiles.Where(x => !x.Exists);
            await DownloadAsync(remainingFiles, _httpService.Client, progressCallback, cancellationToken);
        }


        /// <summary>
        /// Downloads the files from a list of repository links, folder mapping by common prefix.
        /// </summary>
        /// <param name="repositoryFiles">The repository files.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        public async Task DownloadAsync(Dictionary<string, string[]> repositoryFiles, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            var downloadFiles = repositoryFiles.SelectMany(x => GetFileMapping(x.Value, x.Key));
            if (downloadFiles.All(x => x.Exists))
                return;

            var remainingFiles = downloadFiles.Where(x => !x.Exists);
            await DownloadAsync(remainingFiles, _httpService.Client, progressCallback, cancellationToken);
        }


        private static async Task DownloadAsync(IEnumerable<FileDownloadResult> downloadFiles, HttpClient httpClient, IProgress<FileDownloadProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            // Files
            var files = downloadFiles
                .Where(x => !x.Exists)
                .Select(x => new FileDownload(x.Url, x.FileName))
                .ToArray();
            if (files.Length == 0)
                return;

            // Download
            await FileDownloader.DownloadAsync(httpClient, files, progressCallback, cancellationToken);
        }


        private static IEnumerable<FileDownloadResult> GetFileMapping(IEnumerable<string> urls, string outputDirectory)
        {
            var files = FileHelper.GetUrlFileMapping(urls, outputDirectory);
            return GetFileMapping(files);
        }


        private static IEnumerable<FileDownloadResult> GetFileMapping(Dictionary<string, string> files)
        {
            return files.Select(x => new FileDownloadResult
            {
                Url = x.Key,
                FileName = x.Value,
                Exists = File.Exists(x.Value)
            });
        }
    }



    public interface IHttpService
    {
        HttpClient Client { get; }
    }


    public record FileDownloadResult
    {
        public string Url { get; set; }
        public string FileName { get; set; }
        public bool Exists { get; set; }
    }
}