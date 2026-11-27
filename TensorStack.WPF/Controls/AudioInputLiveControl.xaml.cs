// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TensorStack.Media.Audio;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// A live microphone input: the microphone is selected, started and stopped here and its level is shown while it is live.
    /// The host binds <see cref="LiveCommand"/> to the command that uses the audio, that command reads it with <see cref="CaptureAsync(int, int, CancellationToken)"/>.
    /// </summary>
    public partial class AudioInputLiveControl : BaseControl
    {
        private const int LevelCount = 64;
        private const int LevelMilliseconds = 50;
        private const int ChunkMilliseconds = 250;
        private static readonly float[] _emptyLevels = new float[LevelCount];
        private readonly Queue<float> _levelQueue = new Queue<float>();
        private LiveCapture _capture;
        private AudioCaptureDevice _selectedDevice;
        private IReadOnlyList<float> _levels = _emptyLevels;
        private bool _isLive;
        private int _isLevelQueued;

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioInputLiveControl"/> class.
        /// </summary>
        public AudioInputLiveControl()
        {
            Devices = [];
            StartCommand = new AsyncRelayCommand(StartAsync, CanStart);
            StopCommand = new AsyncRelayCommand(StopAsync, CanStop);
            Loaded += async (s, e) => await RefreshDevicesAsync();
            InitializeComponent();
        }

        public static readonly DependencyProperty LiveCommandProperty = DependencyProperty.Register(nameof(LiveCommand), typeof(ICommand), typeof(AudioInputLiveControl));
        public static readonly DependencyProperty StartToolTipProperty = DependencyProperty.Register(nameof(StartToolTip), typeof(string), typeof(AudioInputLiveControl));
        public static readonly DependencyProperty StopToolTipProperty = DependencyProperty.Register(nameof(StopToolTip), typeof(string), typeof(AudioInputLiveControl));

        public AsyncRelayCommand StartCommand { get; }
        public AsyncRelayCommand StopCommand { get; }
        public ObservableCollection<AudioCaptureDevice> Devices { get; }

        /// <summary>
        /// Gets or sets the command of the host that uses the live audio, it is executed when the microphone is started.
        /// The microphone can not be started while the command can not execute.
        /// </summary>
        public ICommand LiveCommand
        {
            get { return (ICommand)GetValue(LiveCommandProperty); }
            set { SetValue(LiveCommandProperty, value); }
        }

        /// <summary>
        /// Gets or sets the tooltip of the start button, null for the default.
        /// </summary>
        public string StartToolTip
        {
            get { return (string)GetValue(StartToolTipProperty); }
            set { SetValue(StartToolTipProperty, value); }
        }

        /// <summary>
        /// Gets or sets the tooltip of the stop button, null for the default.
        /// </summary>
        public string StopToolTip
        {
            get { return (string)GetValue(StopToolTipProperty); }
            set { SetValue(StopToolTipProperty, value); }
        }

        /// <summary>
        /// Gets or sets the microphone, it is remembered for the live inputs and the capture dialog until the app is closed.
        /// </summary>
        public AudioCaptureDevice SelectedDevice
        {
            get { return _selectedDevice; }
            set
            {
                if (SetProperty(ref _selectedDevice, value) && value != null)
                    CaptureSelection.Microphone = value.Name;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the microphone is being captured.
        /// </summary>
        public bool IsLive
        {
            get { return _isLive; }
            private set
            {
                if (SetProperty(ref _isLive, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>
        /// Gets the newest microphone levels, each from 0 to 1, the newest is last.
        /// </summary>
        public IReadOnlyList<float> Levels
        {
            get { return _levels; }
            private set { SetProperty(ref _levels, value); }
        }


        /// <summary>
        /// Captures the selected microphone as a stream of audio chunks until it is stopped, the stream then completes without an exception.
        /// The microphone is read from now on at its own pace: a reader that is slower loses no audio, and the levels stay live.
        /// The host calls <see cref="StopAsync"/> once it is done with the stream, however it ended.
        /// </summary>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="stopToken">A token that also stops the microphone.</param>
        public IAsyncEnumerable<AudioCaptureChunk> CaptureAsync(int sampleRate, int channels, CancellationToken stopToken = default)
        {
            Dispatcher.VerifyAccess();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);

            // A capture that is still live is stopped
            EndCapture(_capture);

            var capture = new LiveCapture(stopToken);
            _capture = capture;
            ClearLevels();
            IsLive = true;

            // Microphone, the chunks wait for the reader
            var device = _selectedDevice;
            var stopCaptureToken = capture.StopToken;
            var chunks = Channel.CreateUnbounded<AudioCaptureChunk>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            _ = Task.Run(() => ReadMicrophoneAsync(capture, stopCaptureToken, device, sampleRate, channels, chunks.Writer));
            return ReadChunksAsync(capture, chunks.Reader);
        }


        /// <summary>
        /// Stops the microphone, the audio stream completes with the audio already captured.
        /// </summary>
        public Task StopAsync()
        {
            EndCapture(_capture);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Reads the microphone until it is stopped: its level is shown for every short chunk and the chunks are written joined to the chunk length.
        /// </summary>
        /// <param name="capture">The capture.</param>
        /// <param name="stopToken">The token that stops the capture.</param>
        /// <param name="device">The microphone, null for the default device.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="writer">The writer of the audio stream, completed when the microphone stops or fails.</param>
        private async Task ReadMicrophoneAsync(LiveCapture capture, CancellationToken stopToken, AudioCaptureDevice device, int sampleRate, int channels, ChannelWriter<AudioCaptureChunk> writer)
        {
            var failure = default(Exception);
            try
            {
                var pending = new List<AudioCaptureChunk>();
                var pendingLength = 0;
                var chunkLength = Math.Max(1, sampleRate * ChunkMilliseconds / 1000) * channels;
                await foreach (var chunk in AudioCapture.CaptureAsync(sampleRate, channels, device, LevelMilliseconds, stopToken).ConfigureAwait(false))
                {
                    // Level
                    AddLevel(chunk.GetPeakLevel());

                    // Audio
                    pending.Add(chunk);
                    pendingLength += chunk.Span.Length;
                    if (pendingLength >= chunkLength)
                    {
                        writer.TryWrite(JoinChunks(pending, pendingLength));
                        pending.Clear();
                        pendingLength = 0;
                    }
                }

                // The audio captured since the last chunk
                if (pendingLength > 0)
                    writer.TryWrite(JoinChunks(pending, pendingLength));
            }
            catch (AudioCaptureException ex)
            {
                failure = new Exception(Errors.MicrophoneStartFailed, ex);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // The reader gets the audio that was captured, then the end of the stream or the failure
                writer.TryComplete(failure);
                _ = Dispatcher.InvokeAsync(() =>
                {
                    EndCapture(capture);
                    capture.Dispose();
                });
            }
        }


        /// <summary>
        /// Returns the captured chunks to the reader, the microphone is stopped if the reader closes or cancels the stream.
        /// </summary>
        /// <param name="capture">The capture.</param>
        /// <param name="reader">The reader of the captured chunks.</param>
        /// <param name="cancellationToken">The token of the reader, it stops the microphone and the stream then completes.</param>
        private async IAsyncEnumerable<AudioCaptureChunk> ReadChunksAsync(LiveCapture capture, ChannelReader<AudioCaptureChunk> reader, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using (cancellationToken.Register(() => Dispatcher.InvokeAsync(() => EndCapture(capture))))
            {
                try
                {
                    await foreach (var chunk in reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                    {
                        yield return chunk;
                    }
                }
                finally
                {
                    _ = Dispatcher.InvokeAsync(() => EndCapture(capture));
                }
            }
        }


        /// <summary>
        /// Joins short chunks into one chunk.
        /// </summary>
        /// <param name="chunks">The chunks, in the order they were captured.</param>
        /// <param name="length">The length of all the chunks, the samples of every channel.</param>
        private static AudioCaptureChunk JoinChunks(List<AudioCaptureChunk> chunks, int length)
        {
            if (chunks.Count == 1)
                return chunks[0];

            var samples = new float[length];
            var offset = 0;
            foreach (var chunk in chunks)
            {
                chunk.Span.CopyTo(samples.AsSpan(offset));
                offset += chunk.Span.Length;
            }

            var lastChunk = chunks[^1];
            return new AudioCaptureChunk(samples, lastChunk.Channels, lastChunk.SampleRate, lastChunk.Timestamp);
        }


        /// <summary>
        /// Ends a capture: the microphone is stopped and, if it is the live capture, the control is ready to start again.
        /// </summary>
        /// <param name="capture">The capture, null if there is none.</param>
        private void EndCapture(LiveCapture capture)
        {
            if (capture == null || !capture.Stop())
                return;

            if (_capture != capture)
                return;

            _capture = null;
            IsLive = false;
            ClearLevels();
        }


        /// <summary>
        /// Starts the microphone by executing the command of the host.
        /// </summary>
        private async Task StartAsync()
        {
            // Devices, a microphone may have been connected since the list was read
            await RefreshDevicesAsync();
            if (Devices.Count == 0)
            {
                await DialogService.ShowErrorAsync(Errors.CaptureErrorTitle, Errors.MicrophoneNotFound);
                return;
            }

            var liveCommand = LiveCommand;
            if (liveCommand != null && liveCommand.CanExecute(null))
                liveCommand.Execute(null);
        }


        /// <summary>
        /// Determines whether the microphone can be started.
        /// </summary>
        private bool CanStart()
        {
            var liveCommand = LiveCommand;
            return !_isLive && liveCommand != null && liveCommand.CanExecute(null);
        }


        /// <summary>
        /// Determines whether the microphone can be stopped.
        /// </summary>
        private bool CanStop()
        {
            return _isLive;
        }


        /// <summary>
        /// Reads the microphones, the one last used is selected, the default device if it is not found.
        /// </summary>
        private async Task RefreshDevicesAsync()
        {
            try
            {
                var devices = await Task.Run(AudioCapture.GetDevices);
                if (!devices.SequenceEqual(Devices))
                {
                    Devices.Clear();
                    foreach (var device in devices)
                        Devices.Add(device);
                }

                // While live the microphone that is captured stays selected
                if (_isLive && _selectedDevice != null && Devices.Contains(_selectedDevice))
                    return;

                SelectedDevice = Devices.FirstOrDefault(x => x.Name == CaptureSelection.Microphone)
                    ?? Devices.FirstOrDefault(x => x.IsDefault)
                    ?? Devices.FirstOrDefault();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioInputLiveControl] Failed to read the microphones: {ex.Message}");
            }
        }


        /// <summary>
        /// Adds a level to the levels that are shown, called on the thread the microphone is read on.
        /// </summary>
        /// <param name="peakLevel">The peak level, from 0 to 1.</param>
        private void AddLevel(float peakLevel)
        {
            lock (_levelQueue)
            {
                // The square root lifts quiet audio that is too small to see on a linear scale
                _levelQueue.Enqueue(MathF.Sqrt(Math.Clamp(peakLevel, 0f, 1f)));
                while (_levelQueue.Count > LevelCount)
                    _levelQueue.Dequeue();
            }

            // Not a background priority: a host that animates while it listens never lets the dispatcher get that far
            if (Interlocked.Exchange(ref _isLevelQueued, 1) == 0)
                _ = Dispatcher.InvokeAsync(UpdateLevels, DispatcherPriority.Normal);
        }


        /// <summary>
        /// Shows the newest levels, the newest level is on the right.
        /// </summary>
        private void UpdateLevels()
        {
            Interlocked.Exchange(ref _isLevelQueued, 0);
            if (!_isLive)
                return;

            var levels = new float[LevelCount];
            lock (_levelQueue)
            {
                _levelQueue.CopyTo(levels, LevelCount - _levelQueue.Count);
            }
            Levels = levels;
        }


        /// <summary>
        /// Clears the levels.
        /// </summary>
        private void ClearLevels()
        {
            lock (_levelQueue)
            {
                _levelQueue.Clear();
            }
            Levels = _emptyLevels;
        }


        /// <summary>
        /// Reads the microphones again when the list is opened, one may have been connected or removed.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void DeviceComboBox_DropDownOpened(object sender, EventArgs e)
        {
            await RefreshDevicesAsync();
        }


        /// <summary>
        /// One capture of the microphone, stopped once by the control, the host or the reader of its audio.
        /// </summary>
        private sealed class LiveCapture : IDisposable
        {
            private readonly CancellationTokenSource _stopSource;
            private bool _isStopped;

            /// <summary>
            /// Initializes a new instance of the <see cref="LiveCapture"/> class.
            /// </summary>
            /// <param name="stopToken">A token of the host that also stops the capture.</param>
            public LiveCapture(CancellationToken stopToken)
            {
                _stopSource = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
                StopToken = _stopSource.Token;
            }

            public CancellationToken StopToken { get; }


            /// <summary>
            /// Stops the capture.
            /// </summary>
            /// <returns><c>true</c> if this call stopped the capture; <c>false</c> if it was stopped before.</returns>
            public bool Stop()
            {
                if (_isStopped)
                    return false;

                _isStopped = true;
                _stopSource.Cancel();
                return true;
            }


            /// <summary>
            /// Releases the capture, after it is stopped and its microphone is closed.
            /// </summary>
            public void Dispose()
            {
                _stopSource.Dispose();
            }
        }
    }
}
