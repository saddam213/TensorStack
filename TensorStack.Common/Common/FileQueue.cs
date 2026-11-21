using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace TensorStack.Common.Common
{
    /// <summary>
    /// Background queue that deletes files and directories, retrying while they are locked.
    /// </summary>
    public static class FileQueue
    {
        private static readonly ConcurrentQueue<(string path, int retries)> _queue = new();
        private static readonly SemaphoreSlim _signal = new(0);
        private static readonly CancellationTokenSource _cts = new();
        private const int MaxRetries = 5;
        private const int RetryDelayMs = 500;


        /// <summary>
        /// Initializes the <see cref="FileQueue"/> class.
        /// </summary>
        static FileQueue()
        {
            Task.Run(WorkerAsync);
        }


        /// <summary>
        /// Queues the file or directory for deletion.
        /// </summary>
        /// <param name="path">The file or directory path.</param>
        public static void Delete(string path)
        {
            Enqueue(path, 0);
        }


        /// <summary>
        /// Stops the queue, anything still queued is not deleted.
        /// </summary>
        public static void Shutdown()
        {
            _cts.Cancel();
        }


        /// <summary>
        /// Adds the path to the queue and signals the worker.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="retries">The retries so far.</param>
        private static void Enqueue(string path, int retries)
        {
            if (_cts.IsCancellationRequested)
                return;

            _queue.Enqueue((path, retries));
            _signal.Release();
        }


        /// <summary>
        /// Deletes queued paths, re-queuing failures after a delay so one locked path does not hold up the rest.
        /// </summary>
        private static async Task WorkerAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    await _signal.WaitAsync(_cts.Token);
                    if (!_queue.TryDequeue(out var item))
                        continue;

                    if (FileHelper.TryDeletePath(item.path))
                        continue;

                    if (item.retries < MaxRetries)
                        _ = RetryAsync(item.path, item.retries + 1);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutdown
            }
        }


        /// <summary>
        /// Re-queues the path after the retry delay.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="retries">The retries so far.</param>
        private static async Task RetryAsync(string path, int retries)
        {
            try
            {
                await Task.Delay(RetryDelayMs, _cts.Token);
                Enqueue(path, retries);
            }
            catch (OperationCanceledException)
            {
                // Shutdown
            }
        }
    }
}
