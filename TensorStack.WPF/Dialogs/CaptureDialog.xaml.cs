// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TensorStack.Common;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Media.Audio;
using TensorStack.Media.Video;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Image;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Dialogs
{
    /// <summary>
    /// Interaction logic for CaptureDialog.xaml
    /// </summary>
    public partial class CaptureDialog : DialogControl
    {
        private const int PreviewSize = 640;
        private const int MinPreviewHeight = 240;
        private const int MaxPreviewHeight = 520;
        private const int AudioPreviewWidth = 520;
        private const int AudioPreviewHeight = 200;
        private const int LevelCount = 64;
        private const int LevelChunkMilliseconds = 50;
        private const float RequestFrameRate = 30f;
        private static readonly TimeSpan TimerInterval = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan FixedLengthMargin = TimeSpan.FromMilliseconds(200);
        private static CaptureResolution _lastResolution;
        private static int _lastCountdown;
        private static bool _lastIsMirrored;

        private readonly DispatcherTimer _timer;
        private readonly CaptureTask _camera = new CaptureTask();
        private readonly CaptureTask _microphone = new CaptureTask();
        private readonly Queue<float> _levelQueue = new Queue<float>();
        private CaptureOptions _options = new CaptureOptions();
        private MediaType _mediaType;
        private CaptureState _state;
        private CameraDevice _selectedCamera;
        private AudioCaptureDevice _selectedMicrophone;
        private CaptureResolution _selectedResolution;
        private CaptureCountdown _selectedCountdown;
        private CancellationTokenSource _countdownCancellation;
        private WriteableBitmap _previewSource;
        private IReadOnlyList<float> _audioLevels;
        private CameraFrame _pendingFrame;
        private CameraFrame _currentFrame;
        private volatile CameraRecording _cameraRecording;
        private volatile AudioRecording _audioRecording;
        private CameraRecording _videoRecording;
        private AudioRecording _videoAudio;
        private ImageInput _imageResult;
        private AudioInput _audioResult;
        private TimeSpan _resultDuration;
        private TimeSpan _recordLength;
        private float _videoFrameRate;
        private int _videoFrameCount;
        private string _resultFile;
        private string _message;
        private string _statusMessage;
        private string _timeText;
        private double _previewWidth = PreviewSize;
        private double _previewHeight = PreviewSize * 9 / 16;
        private long _recordTimestamp;
        private double _cameraFrameRate;
        private double _statusFrameRate;
        private int _countdownValue;
        private int _isPreviewQueued;
        private int _isLevelQueued;
        private bool _isPreviewFrozen;
        private bool _isFixedLength;
        private bool _isStatusWarning;
        private bool _isMirrored;
        private bool _isAudioEnabled = true;
        private bool _isPlaying;
        private bool _isStarted;
        private bool _isClosed;

        /// <summary>
        /// Initializes a new instance of the <see cref="CaptureDialog"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public CaptureDialog(IUIConfiguration configuration)
        {
            Settings = configuration;
            Cameras = new ObservableCollection<CameraDevice>();
            Microphones = new ObservableCollection<AudioCaptureDevice>();
            Resolutions = [new CaptureResolution(640, 480), new CaptureResolution(1280, 720), new CaptureResolution(1920, 1080)];
            Countdowns = [new CaptureCountdown(0, Default.TimerOff), .. new[] { 3, 5, 10 }.Select(x => new CaptureCountdown(x, string.Format(Default.SecondsFormat, x)))];
            SaveCommand = new AsyncRelayCommand(SaveAsync, CanExecuteSave);
            CancelCommand = new AsyncRelayCommand(CancelAsync, CanExecuteCancel);
            CaptureCommand = new AsyncRelayCommand(CaptureAsync, CanCapture);
            StopCommand = new AsyncRelayCommand(StopAsync, CanStop);
            RetakeCommand = new AsyncRelayCommand(RetakeAsync, CanRetake);
            PlayCommand = new AsyncRelayCommand(PlayAsync, CanPlay);
            _timer = new DispatcherTimer(TimerInterval, DispatcherPriority.Normal, OnTimerTick, Dispatcher);
            _timer.Stop();
            _selectedResolution = Resolutions.FirstOrDefault(x => x == _lastResolution) ?? Resolutions[1];
            _selectedCountdown = Countdowns.FirstOrDefault(x => x.Seconds == _lastCountdown) ?? Countdowns[0];
            _isMirrored = _lastIsMirrored;
            InitializeComponent();
        }

        public IUIConfiguration Settings { get; }
        public AsyncRelayCommand SaveCommand { get; }
        public AsyncRelayCommand CancelCommand { get; }
        public AsyncRelayCommand CaptureCommand { get; }
        public AsyncRelayCommand StopCommand { get; }
        public AsyncRelayCommand RetakeCommand { get; }
        public AsyncRelayCommand PlayCommand { get; }
        public ObservableCollection<CameraDevice> Cameras { get; }
        public ObservableCollection<AudioCaptureDevice> Microphones { get; }
        public IReadOnlyList<CaptureResolution> Resolutions { get; }
        public IReadOnlyList<CaptureCountdown> Countdowns { get; }

        public MediaType MediaType => _mediaType;
        public bool IsImageMode => _mediaType == MediaType.Image;
        public bool IsVideoMode => _mediaType == MediaType.Video;
        public bool IsAudioMode => _mediaType == MediaType.Audio;
        public bool IsCameraMode => _mediaType != MediaType.Audio;
        public bool IsMicrophoneMode => _mediaType != MediaType.Image;
        public bool IsStarting => _state == CaptureState.Starting;
        public bool IsLive => _state == CaptureState.Live;
        public bool IsCountdown => _state == CaptureState.Countdown;
        public bool IsRecording => _state == CaptureState.Recording;
        public bool IsProcessing => _state == CaptureState.Processing;
        public bool IsReviewing => _state == CaptureState.Review;
        public bool IsFailed => _state == CaptureState.Failed;
        public bool IsBusy => IsStarting || IsProcessing;
        public bool IsCapturing => IsCountdown || IsRecording || IsProcessing;
        public bool IsCaptureVisible => !IsRecording && !IsCountdown && !IsReviewing && !IsFailed;
        public bool IsStopVisible => IsRecording || IsCountdown;
        public bool IsPlayVisible => IsReviewing && !IsImageMode;
        public bool IsRetakeVisible => IsReviewing || IsFailed;
        public string RetakeText => IsFailed ? Default.Retry : Default.Retake;
        public bool IsPreviewVisible => IsCameraMode && !IsStarting && !IsFailed && !(IsReviewing && IsVideoMode);
        public bool IsPlaceholderVisible => IsCameraMode && (IsStarting || IsFailed);
        public bool IsTimeVisible => IsVideoMode && (IsRecording || IsReviewing);
        public string CaptureText => _mediaType switch { MediaType.Video => Default.Record, MediaType.Audio => Default.CaptureAudio, _ => Default.Capture };
        public string CaptureIcon => _mediaType switch { MediaType.Video => "f03d", MediaType.Audio => "f130", _ => "f030" };
        public double PreviewScale => _isMirrored ? -1 : 1;

        /// <summary>
        /// Gets the file the audio or video was recorded to in the temporary directory.
        /// An image has no file, <see cref="GetResultFileAsync"/> saves it to one.
        /// </summary>
        public string ResultFile => _resultFile;

        public CaptureState State
        {
            get { return _state; }
            private set
            {
                if (!SetProperty(ref _state, value))
                    return;

                NotifyPropertyChanged(nameof(IsStarting));
                NotifyPropertyChanged(nameof(IsLive));
                NotifyPropertyChanged(nameof(IsCountdown));
                NotifyPropertyChanged(nameof(IsRecording));
                NotifyPropertyChanged(nameof(IsProcessing));
                NotifyPropertyChanged(nameof(IsReviewing));
                NotifyPropertyChanged(nameof(IsFailed));
                NotifyPropertyChanged(nameof(IsBusy));
                NotifyPropertyChanged(nameof(IsCapturing));
                NotifyPropertyChanged(nameof(IsCaptureVisible));
                NotifyPropertyChanged(nameof(IsStopVisible));
                NotifyPropertyChanged(nameof(IsPlayVisible));
                NotifyPropertyChanged(nameof(IsRetakeVisible));
                NotifyPropertyChanged(nameof(RetakeText));
                NotifyPropertyChanged(nameof(IsPreviewVisible));
                NotifyPropertyChanged(nameof(IsPlaceholderVisible));
                NotifyPropertyChanged(nameof(IsTimeVisible));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public CameraDevice SelectedCamera
        {
            get { return _selectedCamera; }
            set
            {
                if (SetProperty(ref _selectedCamera, value))
                    RestartCamera();
            }
        }

        public CaptureResolution SelectedResolution
        {
            get { return _selectedResolution; }
            set
            {
                if (SetProperty(ref _selectedResolution, value))
                    RestartCamera();
            }
        }

        public AudioCaptureDevice SelectedMicrophone
        {
            get { return _selectedMicrophone; }
            set
            {
                if (SetProperty(ref _selectedMicrophone, value))
                    RestartMicrophone();
            }
        }

        public CaptureCountdown SelectedCountdown
        {
            get { return _selectedCountdown; }
            set { SetProperty(ref _selectedCountdown, value); }
        }

        public bool IsMirrored
        {
            get { return _isMirrored; }
            set
            {
                SetProperty(ref _isMirrored, value);
                NotifyPropertyChanged(nameof(PreviewScale));
            }
        }

        public bool IsAudioEnabled
        {
            get { return _isAudioEnabled; }
            set
            {
                if (SetProperty(ref _isAudioEnabled, value))
                    RestartMicrophone();
            }
        }

        public bool IsPlaying
        {
            get { return _isPlaying; }
            private set { SetProperty(ref _isPlaying, value); }
        }

        public WriteableBitmap PreviewSource
        {
            get { return _previewSource; }
            private set { SetProperty(ref _previewSource, value); }
        }

        public IReadOnlyList<float> AudioLevels
        {
            get { return _audioLevels; }
            private set { SetProperty(ref _audioLevels, value); }
        }

        public double PreviewWidth
        {
            get { return _previewWidth; }
            private set { SetProperty(ref _previewWidth, value); }
        }

        public double PreviewHeight
        {
            get { return _previewHeight; }
            private set { SetProperty(ref _previewHeight, value); }
        }

        public int CountdownValue
        {
            get { return _countdownValue; }
            private set { SetProperty(ref _countdownValue, value); }
        }

        public string Message
        {
            get { return _message; }
            private set { SetProperty(ref _message, value); }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            private set { SetProperty(ref _statusMessage, value); }
        }

        public string TimeText
        {
            get { return _timeText; }
            private set { SetProperty(ref _timeText, value); }
        }


        /// <summary>
        /// Shows the dialog to capture an image or video from a camera, or audio from a microphone.
        /// </summary>
        /// <param name="mediaType">The media to capture: an image, a video or audio.</param>
        /// <param name="options">The capture options, null for the defaults.</param>
        /// <returns><c>true</c> if media was captured and accepted, the result is read with the method for the media type.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">The media type can't be captured</exception>
        public Task<bool> ShowDialogAsync(MediaType mediaType, CaptureOptions options = default)
        {
            if (mediaType == MediaType.Text)
                throw new ArgumentOutOfRangeException(nameof(mediaType), "Text can not be captured.");

            _mediaType = mediaType;
            _options = options ?? new CaptureOptions();
            _isAudioEnabled = _options.IsAudioEnabled;
            if (mediaType == MediaType.Audio)
            {
                _previewWidth = AudioPreviewWidth;
                _previewHeight = AudioPreviewHeight;
            }

            // The smallest camera resolution that covers the crop size, so the camera is not enlarged
            if (_options.CropWidth > 0 && _options.CropHeight > 0)
                _selectedResolution = Resolutions.FirstOrDefault(x => x.Width >= _options.CropWidth && x.Height >= _options.CropHeight) ?? Resolutions[Resolutions.Count - 1];

            Title = mediaType switch
            {
                MediaType.Video => Default.CaptureVideo,
                MediaType.Audio => Default.CaptureAudio,
                _ => Default.CaptureImage
            };

            // The bindings were read when the dialog was created, before the mode was known
            NotifyPropertyChanged(string.Empty);
            return ShowDialogAsync();
        }


        /// <summary>
        /// Gets the captured image, null if the dialog was not in image mode or was cancelled.
        /// </summary>
        public ImageInput GetImageResult()
        {
            return _imageResult;
        }


        /// <summary>
        /// Gets the recorded audio, null if the dialog was not in audio mode or was cancelled.
        /// The source file of the audio is the recording in the temporary directory.
        /// </summary>
        public AudioInput GetAudioResult()
        {
            return _audioResult;
        }


        /// <summary>
        /// Gets the recorded video as a VideoSequence (in-memory) with its audio, null if the dialog was not in video mode or was cancelled.
        /// The source file of the video is the recording in the temporary directory, use <see cref="ResultFile"/> when only the file is needed.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<VideoInput> GetVideoResultAsync(CancellationToken cancellationToken = default)
        {
            if (_videoRecording == null)
                return null;

            var videoSequence = await _videoRecording.ToSequenceAsync(_videoFrameRate, _videoFrameCount, _videoAudio, cancellationToken);
            return new VideoInput(_resultFile, videoSequence);
        }


        /// <summary>
        /// Moves the capture to the history folder, a capture is a new creation that is kept when the temporary folder is cleared.
        /// </summary>
        /// <returns>The file of the capture, null if there is no capture.</returns>
        public string MoveResultToHistory()
        {
            _resultFile = Settings.MoveToHistory(_resultFile, "Capture");
            return _resultFile;
        }


        /// <summary>
        /// Gets the captured media as a file in the temporary directory, null if the dialog was cancelled.
        /// Audio and video are the recording, an image has no file until it is saved here as a PNG.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<string> GetResultFileAsync(CancellationToken cancellationToken = default)
        {
            if (_resultFile == null && _imageResult != null)
            {
                var imageFile = FileHelper.RandomFileName(Settings.DirectoryTemp, "png");
                await _imageResult.SaveAsync(imageFile, cancellationToken);
                _resultFile = imageFile;
            }
            return _resultFile;
        }


        /// <summary>
        /// Starts the devices once the dialog is loaded.
        /// </summary>
        protected override async void OnLoaded()
        {
            base.OnLoaded();
            await StartAsync();
        }


        /// <summary>
        /// Finds the cameras and microphones and starts the ones last used.
        /// </summary>
        private async Task StartAsync()
        {
            try
            {
                State = CaptureState.Starting;
                Message = IsCameraMode ? Default.StartingCamera : Default.StartingMicrophone;

                // Devices
                var cameras = IsCameraMode ? await Task.Run(CameraCapture.GetDevices) : [];
                var microphones = IsMicrophoneMode ? await Task.Run(AudioCapture.GetDevices) : [];
                if (_isClosed)
                    return;

                foreach (var camera in cameras)
                    Cameras.Add(camera);
                foreach (var microphone in microphones)
                    Microphones.Add(microphone);

                _selectedCamera = Cameras.FirstOrDefault(x => x.Name == CaptureSelection.Camera) ?? Cameras.FirstOrDefault();
                _selectedMicrophone = Microphones.FirstOrDefault(x => x.Name == CaptureSelection.Microphone) ?? Microphones.FirstOrDefault(x => x.IsDefault) ?? Microphones.FirstOrDefault();
                NotifyPropertyChanged(nameof(SelectedCamera));
                NotifyPropertyChanged(nameof(SelectedMicrophone));
                _isStarted = true;

                // Capture
                await StartDevicesAsync();
            }
            catch (Exception ex)
            {
                ShowFailure(ex.Message);
            }
        }


        /// <summary>
        /// Starts the camera and microphone the mode uses, the dialog is live once the first frame or audio arrives.
        /// </summary>
        private async Task StartDevicesAsync()
        {
            _isPreviewFrozen = false;
            _isStatusWarning = false;
            StatusMessage = null;
            TimeText = FormatTime(TimeSpan.Zero, GetRecordLength());
            if (IsCameraMode && _selectedCamera == null)
            {
                ShowFailure(Errors.CameraNotFound);
                return;
            }
            if (IsAudioMode && _selectedMicrophone == null)
            {
                ShowFailure(Errors.MicrophoneNotFound);
                return;
            }

            State = CaptureState.Starting;
            Message = IsCameraMode ? Default.StartingCamera : Default.StartingMicrophone;
            if (IsCameraMode)
                await StartCameraAsync();
            if (IsMicrophoneMode)
                await StartMicrophoneAsync();
        }


        /// <summary>
        /// Starts the selected camera, a camera that is already running is stopped first.
        /// </summary>
        private Task StartCameraAsync()
        {
            var device = _selectedCamera;
            var resolution = _selectedResolution;
            if (_isClosed || device == null || resolution == null)
                return _camera.StopAsync();

            return _camera.StartAsync(stopToken => RunCameraAsync(device, resolution, stopToken), OnCameraStarting);
        }


        /// <summary>
        /// Called once the last camera has stopped and before the next starts, the frame of the last camera can no longer be captured.
        /// </summary>
        private void OnCameraStarting()
        {
            Interlocked.Exchange(ref _pendingFrame, null)?.Dispose();
            _currentFrame?.Dispose();
            _currentFrame = null;
            if (_isClosed || IsCapturing || IsReviewing)
                return;

            if (!_isStatusWarning)
                StatusMessage = null;

            State = CaptureState.Starting;
            Message = Default.StartingCamera;
        }


        /// <summary>
        /// Starts the selected microphone, a microphone that is already running is stopped first.
        /// </summary>
        private Task StartMicrophoneAsync()
        {
            var device = _selectedMicrophone;
            if (_isClosed || device == null || (IsVideoMode && !_isAudioEnabled))
            {
                ClearLevels();
                return _microphone.StopAsync();
            }

            return _microphone.StartAsync(stopToken => RunMicrophoneAsync(device, stopToken));
        }


        /// <summary>
        /// Restarts the camera after the camera or resolution is changed.
        /// </summary>
        private async void RestartCamera()
        {
            if (!_isStarted || IsCapturing || IsReviewing || !IsCameraMode)
                return;

            try
            {
                State = CaptureState.Starting;
                Message = Default.StartingCamera;
                await StartCameraAsync();
            }
            catch (Exception ex)
            {
                ShowFailure(ex.Message);
            }
        }


        /// <summary>
        /// Restarts the microphone after the microphone is changed or audio is turned on or off.
        /// </summary>
        private async void RestartMicrophone()
        {
            if (!_isStarted || IsCapturing || IsReviewing || !IsMicrophoneMode)
                return;

            try
            {
                _isStatusWarning = false;
                StatusMessage = null;
                if (IsAudioMode)
                {
                    State = CaptureState.Starting;
                    Message = Default.StartingMicrophone;
                }
                await StartMicrophoneAsync();
            }
            catch (Exception ex)
            {
                ShowFailure(ex.Message);
            }
        }


        /// <summary>
        /// Reads the camera on a background thread until stopped, frames are recorded while recording and the newest frame is shown.
        /// </summary>
        /// <param name="device">The camera.</param>
        /// <param name="resolution">The resolution.</param>
        /// <param name="stopToken">The token that stops the camera.</param>
        private async Task RunCameraAsync(CameraDevice device, CaptureResolution resolution, CancellationToken stopToken)
        {
            try
            {
                var frameRateCount = 0;
                var frameRateTimestamp = 0L;
                Volatile.Write(ref _cameraFrameRate, 0);
                await foreach (var cameraFrame in CameraCapture.CaptureAsync(device, resolution.Width, resolution.Height, RequestFrameRate, stopToken).ConfigureAwait(false))
                {
                    // Size, the frame is fitted to the crop size here so the preview shows the camera as it is captured
                    var frame = GetCropFrame(cameraFrame);

                    // Recording
                    var recording = _cameraRecording;
                    if (recording != null && frame.Timestamp >= Volatile.Read(ref _recordTimestamp))
                        recording.Add(frame);

                    // Frame rate, measured here as the preview can show fewer frames than the camera sends
                    if (frameRateTimestamp == 0)
                    {
                        frameRateTimestamp = frame.Timestamp;
                    }
                    else
                    {
                        frameRateCount++;
                        var elapsed = Stopwatch.GetElapsedTime(frameRateTimestamp, frame.Timestamp);
                        if (elapsed >= TimeSpan.FromSeconds(1))
                        {
                            Volatile.Write(ref _cameraFrameRate, frameRateCount / elapsed.TotalSeconds);
                            frameRateTimestamp = frame.Timestamp;
                            frameRateCount = 0;
                        }
                    }

                    // Preview, the newest frame replaces a frame the preview has not shown yet
                    Interlocked.Exchange(ref _pendingFrame, frame)?.Dispose();
                    if (Interlocked.Exchange(ref _isPreviewQueued, 1) == 0)
                        _ = Dispatcher.InvokeAsync(UpdatePreview, DispatcherPriority.Background);
                }
            }
            catch (Exception ex)
            {
                _ = Dispatcher.InvokeAsync(() => OnCameraFailed(ex, stopToken));
            }
        }


        /// <summary>
        /// Fits a camera frame to the crop size, the camera frame is disposed if a frame of the crop size is created from it.
        /// </summary>
        /// <param name="frame">The camera frame.</param>
        private CameraFrame GetCropFrame(CameraFrame frame)
        {
            var width = _options.CropWidth;
            var height = _options.CropHeight;
            if (width <= 0 || height <= 0 || (frame.Width == width && frame.Height == height))
                return frame;

            using (frame)
            {
                return frame.Resize(width, height, _options.ResizeMode);
            }
        }


        /// <summary>
        /// Reads the microphone on a background thread until stopped, audio is recorded while recording and its level is shown.
        /// </summary>
        /// <param name="device">The microphone.</param>
        /// <param name="stopToken">The token that stops the microphone.</param>
        private async Task RunMicrophoneAsync(AudioCaptureDevice device, CancellationToken stopToken)
        {
            try
            {
                await foreach (var chunk in AudioCapture.CaptureAsync(_options.SampleRate, _options.Channels, device, LevelChunkMilliseconds, stopToken).ConfigureAwait(false))
                {
                    // Recording, audio from before the recording started is kept as the range is cut by time
                    _audioRecording?.Add(chunk);

                    // Level
                    lock (_levelQueue)
                    {
                        _levelQueue.Enqueue(GetLevel(chunk.GetPeakLevel()));
                        while (_levelQueue.Count > LevelCount)
                            _levelQueue.Dequeue();
                    }
                    if (Interlocked.Exchange(ref _isLevelQueued, 1) == 0)
                        _ = Dispatcher.InvokeAsync(UpdateLevels, DispatcherPriority.Background);
                }
            }
            catch (Exception ex)
            {
                _ = Dispatcher.InvokeAsync(() => OnMicrophoneFailed(ex, stopToken));
            }
        }


        /// <summary>
        /// Shows the newest camera frame.
        /// </summary>
        private unsafe void UpdatePreview()
        {
            Interlocked.Exchange(ref _isPreviewQueued, 0);
            var frame = Interlocked.Exchange(ref _pendingFrame, null);
            if (frame == null)
                return;

            if (_isClosed || _isPreviewFrozen)
            {
                frame.Dispose();
                return;
            }

            // Bitmap, the preview takes the shape of the camera
            if (_previewSource == null || _previewSource.PixelWidth != frame.Width || _previewSource.PixelHeight != frame.Height)
            {
                PreviewSource = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null);
                PreviewHeight = Math.Clamp(Math.Round(PreviewWidth * frame.Height / frame.Width), MinPreviewHeight, MaxPreviewHeight);
                _statusFrameRate = 0;
            }

            var pixels = frame.Pixels;
            fixed (byte* buffer = pixels)
            {
                _previewSource.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), (nint)buffer, pixels.Length, frame.Stride);
            }

            // Status, updated when the frame rate of the camera is measured again
            var cameraFrameRate = Volatile.Read(ref _cameraFrameRate);
            if (cameraFrameRate > 0 && cameraFrameRate != _statusFrameRate)
            {
                _statusFrameRate = cameraFrameRate;
                if (!_isStatusWarning)
                    StatusMessage = GetStatus(frame.Width, frame.Height, cameraFrameRate);
            }

            // The frame is kept, it is the image that is captured
            _currentFrame?.Dispose();
            _currentFrame = frame;
            if (State == CaptureState.Starting)
                State = CaptureState.Live;
        }


        /// <summary>
        /// Gets the status of the camera: the size that is captured and the frame rate, a video shows the frame rate and frame count it is recorded with.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="cameraFrameRate">The frame rate of the camera.</param>
        private string GetStatus(int width, int height, double cameraFrameRate)
        {
            var frameRate = IsVideoMode && GetFrameRate() > 0 ? GetFrameRate() : Math.Round(cameraFrameRate);
            var status = $"{width} x {height} @ {frameRate:0.##} fps";
            if (IsVideoMode && _options.FrameCount > 0)
                status += $", {_options.FrameCount} {Default.Frames}";

            return status;
        }


        /// <summary>
        /// Shows the newest microphone levels, the newest level is on the right.
        /// </summary>
        private void UpdateLevels()
        {
            Interlocked.Exchange(ref _isLevelQueued, 0);
            if (_isClosed || IsReviewing || IsProcessing)
                return;

            var levels = new float[LevelCount];
            lock (_levelQueue)
            {
                _levelQueue.CopyTo(levels, LevelCount - _levelQueue.Count);
            }
            AudioLevels = levels;
            if (IsAudioMode && State == CaptureState.Starting)
                State = CaptureState.Live;
        }


        /// <summary>
        /// Clears the microphone levels.
        /// </summary>
        private void ClearLevels()
        {
            lock (_levelQueue)
            {
                _levelQueue.Clear();
            }
            AudioLevels = null;
        }


        /// <summary>
        /// Called when the camera fails, a failure of a camera that was stopped is ignored.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="stopToken">The token that stops the camera.</param>
        private void OnCameraFailed(Exception exception, CancellationToken stopToken)
        {
            if (_isClosed || stopToken.IsCancellationRequested)
                return;

            Debug.WriteLine($"[CaptureDialog] Camera failed: {exception.Message}");
            DiscardRecording();
            ShowFailure(Errors.CameraStartFailed);
        }


        /// <summary>
        /// Called when the microphone fails, a failure of a microphone that was stopped is ignored.
        /// A video is recorded without audio, an audio recording has nothing to record.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="stopToken">The token that stops the microphone.</param>
        private void OnMicrophoneFailed(Exception exception, CancellationToken stopToken)
        {
            if (_isClosed || stopToken.IsCancellationRequested)
                return;

            Debug.WriteLine($"[CaptureDialog] Microphone failed: {exception.Message}");
            ClearLevels();
            if (IsAudioMode)
            {
                DiscardRecording();
                ShowFailure(Errors.MicrophoneStartFailed);
                return;
            }

            _isStatusWarning = true;
            StatusMessage = Errors.MicrophoneStartFailed;
        }


        /// <summary>
        /// Shows a failure in place of the preview.
        /// </summary>
        /// <param name="message">The message.</param>
        private void ShowFailure(string message)
        {
            Message = message;
            State = CaptureState.Failed;
        }


        /// <summary>
        /// Captures the image or starts recording, after the countdown.
        /// </summary>
        private async Task CaptureAsync()
        {
            try
            {
                if (!await CountdownAsync())
                    return;

                if (IsImageMode)
                    await CaptureImageAsync();
                else
                    StartRecording();
            }
            catch (Exception ex)
            {
                await DialogService.ShowErrorAsync(Errors.CaptureErrorTitle, ex.Message);
                await RetakeAsync();
            }
        }


        /// <summary>
        /// Determines whether an image can be captured or a recording started.
        /// </summary>
        private bool CanCapture()
        {
            return IsLive;
        }


        /// <summary>
        /// Counts down the selected seconds.
        /// </summary>
        /// <returns><c>true</c> if the countdown completed, <c>false</c> if it was stopped.</returns>
        private async Task<bool> CountdownAsync()
        {
            var seconds = _selectedCountdown?.Seconds ?? 0;
            if (seconds <= 0)
                return true;

            using (var countdownCancellation = new CancellationTokenSource())
            {
                _countdownCancellation = countdownCancellation;
                try
                {
                    State = CaptureState.Countdown;
                    for (int i = seconds; i > 0; i--)
                    {
                        CountdownValue = i;
                        await Task.Delay(TimeSpan.FromSeconds(1), countdownCancellation.Token);
                    }

                    // A device failed during the countdown
                    return IsCountdown;
                }
                catch (OperationCanceledException)
                {
                    if (IsCountdown)
                        State = CaptureState.Live;

                    return false;
                }
                finally
                {
                    _countdownCancellation = null;
                }
            }
        }


        /// <summary>
        /// Captures the frame the preview is showing, the camera is stopped while the image is reviewed.
        /// </summary>
        private async Task CaptureImageAsync()
        {
            // Frame, the preview stays on the frame that is captured
            var frame = _currentFrame;
            if (frame == null)
                return;

            _currentFrame = null;
            _isPreviewFrozen = true;
            State = CaptureState.Processing;
            Message = null;
            try
            {
                var isMirrored = _isMirrored;
                _imageResult = await Task.Run(() => new ImageInput(frame.ToTensor(isMirrored)));
            }
            finally
            {
                frame.Dispose();
            }

            // Result
            await _camera.StopAsync();
            StatusMessage = $"{_imageResult.Width} x {_imageResult.Height}";
            State = CaptureState.Review;
        }


        /// <summary>
        /// Starts recording the camera and microphone.
        /// </summary>
        private void StartRecording()
        {
            _isFixedLength = GetFixedLength() > TimeSpan.Zero;
            _recordLength = GetRecordLength();
            Volatile.Write(ref _recordTimestamp, Stopwatch.GetTimestamp());
            _audioRecording = _microphone.IsRunning ? new AudioRecording() : null;
            _cameraRecording = IsVideoMode ? new CameraRecording(_isMirrored) : null;
            TimeText = FormatTime(TimeSpan.Zero, _recordLength);
            State = CaptureState.Recording;
            _timer.Start();
        }


        /// <summary>
        /// Gets the frame rate of a recorded video, zero for the frame rate of the camera.
        /// A frame count with no frame rate is recorded at the frame rate requested from the camera, so its length is known before it is recorded.
        /// </summary>
        private float GetFrameRate()
        {
            if (_options.FrameRate > 0)
                return _options.FrameRate;

            return _options.FrameCount > 0 ? RequestFrameRate : 0;
        }


        /// <summary>
        /// Gets the exact length of a recording, zero when it can be any length.
        /// </summary>
        private TimeSpan GetFixedLength()
        {
            if (IsVideoMode && _options.FrameCount > 0)
                return TimeSpan.FromSeconds(_options.FrameCount / GetFrameRate());

            return _options.Duration > TimeSpan.Zero ? _options.Duration : TimeSpan.Zero;
        }


        /// <summary>
        /// Gets the length a recording is stopped at, its exact length or the maximum duration when it can be any length.
        /// </summary>
        private TimeSpan GetRecordLength()
        {
            var fixedLength = GetFixedLength();
            return fixedLength > TimeSpan.Zero ? fixedLength : _options.MaxDuration;
        }


        /// <summary>
        /// Stops the countdown or the recording.
        /// </summary>
        private async Task StopAsync()
        {
            if (IsCountdown)
            {
                _countdownCancellation?.Cancel();
                return;
            }

            // A recording of an exact length that is stopped early is too short to use
            if (IsRecording && _isFixedLength)
            {
                DiscardRecording();
                TimeText = FormatTime(TimeSpan.Zero, _recordLength);
                State = CaptureState.Live;
                return;
            }

            await StopRecordingAsync();
        }


        /// <summary>
        /// Determines whether there is a countdown or recording to stop.
        /// </summary>
        private bool CanStop()
        {
            return IsCountdown || IsRecording;
        }


        /// <summary>
        /// Stops recording and saves the recording to the temporary directory, the devices are stopped while it is reviewed.
        /// </summary>
        private async Task StopRecordingAsync()
        {
            if (!IsRecording)
                return;

            var stopTimestamp = Stopwatch.GetTimestamp();
            try
            {
                _timer.Stop();
                State = CaptureState.Processing;
                Message = Default.ProcessingRecording;

                // Devices, frames stop being recorded now and the audio is recorded until the microphone stops so it covers the last frame
                var cameraRecording = _cameraRecording;
                _cameraRecording = null;
                await Task.WhenAll(_camera.StopAsync(), _microphone.StopAsync());
                var audioRecording = _audioRecording;
                _audioRecording = null;

                // Recording
                if (IsVideoMode)
                {
                    if (cameraRecording == null || cameraRecording.FrameCount == 0)
                        throw new Exception(Errors.CaptureEmpty);

                    // Length, an exact length is an exact number of frames at the frame rate
                    var frameRate = GetFrameRate();
                    if (frameRate <= 0)
                        frameRate = cameraRecording.OutputFrameRate;

                    var frameCount = _options.FrameCount;
                    if (frameCount <= 0 && _isFixedLength)
                        frameCount = Math.Max(1, (int)Math.Round(_recordLength.TotalSeconds * frameRate));

                    var videoFile = FileHelper.RandomFileName(Settings.DirectoryTemp, "mp4");
                    await cameraRecording.SaveAsync(videoFile, frameRate, frameCount, audioRecording);
                    if (DeleteIfClosed(videoFile))
                        return;

                    _videoRecording = cameraRecording;
                    _videoAudio = audioRecording;
                    _videoFrameRate = frameRate;
                    _videoFrameCount = frameCount;
                    _resultFile = videoFile;
                    _resultDuration = frameCount > 0 ? TimeSpan.FromSeconds(frameCount / frameRate) : cameraRecording.Duration;
                    ClearLevels();
                }
                else
                {
                    // Length, an exact length ends that long after the start however late it was stopped
                    var startTimestamp = Volatile.Read(ref _recordTimestamp);
                    var endTimestamp = _isFixedLength ? startTimestamp + (long)Math.Round(_recordLength.TotalSeconds * Stopwatch.Frequency) : stopTimestamp;
                    var audio = audioRecording?.GetAudio(startTimestamp, endTimestamp);
                    if (audio == null)
                        throw new Exception(Errors.CaptureEmpty);

                    var audioFile = FileHelper.RandomFileName(Settings.DirectoryTemp, "wav");
                    var audioInput = new AudioInput(audio);
                    await audioInput.SaveAsync(audioFile);
                    if (DeleteIfClosed(audioFile))
                        return;

                    _audioResult = audioInput;
                    _resultFile = audioFile;
                    _resultDuration = audio.Duration;
                    AudioLevels = GetLevels(audio);
                }

                // Review
                StatusMessage = null;
                State = CaptureState.Review;
                PlaybackControl.Source = new Uri(_resultFile);
                await PlayAsync();
            }
            catch (Exception ex)
            {
                if (_isClosed)
                    return;

                await DialogService.ShowErrorAsync(Errors.CaptureErrorTitle, ex.Message);
                await RetakeAsync();
            }
        }


        /// <summary>
        /// Deletes a recording that finished saving after the dialog was closed.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <returns><c>true</c> if the dialog is closed.</returns>
        private bool DeleteIfClosed(string filename)
        {
            if (!_isClosed)
                return false;

            FileHelper.QueueDeleteFile(filename);
            return true;
        }


        /// <summary>
        /// Drops a recording that is in progress, when a device fails.
        /// </summary>
        private void DiscardRecording()
        {
            _timer.Stop();
            _countdownCancellation?.Cancel();
            _cameraRecording = null;
            _audioRecording = null;
        }


        /// <summary>
        /// Discards the capture and starts the devices again.
        /// </summary>
        private async Task RetakeAsync()
        {
            try
            {
                ClearResult();
                ClearLevels();
                await StartDevicesAsync();
            }
            catch (Exception ex)
            {
                ShowFailure(ex.Message);
            }
        }


        /// <summary>
        /// Determines whether there is a capture to take again.
        /// </summary>
        private bool CanRetake()
        {
            return IsReviewing || IsFailed;
        }


        /// <summary>
        /// Plays or pauses the recording.
        /// </summary>
        private Task PlayAsync()
        {
            if (_isPlaying)
            {
                PlaybackControl.Pause();
                IsPlaying = false;
                return Task.CompletedTask;
            }

            PlaybackControl.Play();
            IsPlaying = true;
            _timer.Start();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether there is a recording to play.
        /// </summary>
        private bool CanPlay()
        {
            return IsReviewing && !IsImageMode;
        }


        /// <summary>
        /// Stops and closes the recording so its file is released.
        /// </summary>
        private void ClosePlayback()
        {
            _timer.Stop();
            PlaybackControl.Stop();
            PlaybackControl.Close();
            PlaybackControl.Source = null;
            IsPlaying = false;
        }


        /// <summary>
        /// Clears the capture, the recorded file is deleted.
        /// </summary>
        private void ClearResult()
        {
            ClosePlayback();
            FileHelper.QueueDeleteFile(_resultFile);
            _imageResult?.Dispose();
            _imageResult = null;
            _audioResult = null;
            _videoRecording = null;
            _videoAudio = null;
            _videoFrameRate = 0;
            _videoFrameCount = 0;
            _resultFile = null;
            _resultDuration = TimeSpan.Zero;
        }


        /// <summary>
        /// Stops the countdown, recording and devices.
        /// </summary>
        private async Task StopDevicesAsync()
        {
            _isClosed = true;
            _timer.Stop();
            _countdownCancellation?.Cancel();
            _cameraRecording = null;
            _audioRecording = null;
            await Task.WhenAll(_camera.StopAsync(), _microphone.StopAsync());
        }


        /// <summary>
        /// Accepts the capture and closes the dialog.
        /// </summary>
        protected override async Task SaveAsync()
        {
            ClosePlayback();
            await base.SaveAsync();
        }


        /// <summary>
        /// Determines whether there is a capture to accept.
        /// </summary>
        protected override bool CanExecuteSave()
        {
            return IsReviewing;
        }


        /// <summary>
        /// Discards the capture and closes the dialog.
        /// </summary>
        protected override async Task CancelAsync()
        {
            await StopDevicesAsync();
            ClearResult();
            await base.CancelAsync();
        }


        /// <summary>
        /// Discards the capture and closes the dialog.
        /// </summary>
        protected override async Task CloseAsync()
        {
            await StopDevicesAsync();
            ClearResult();
            await base.CloseAsync();
        }


        /// <summary>
        /// Stops the devices when the dialog is closed, however it was closed.
        /// </summary>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected override void OnClosed(EventArgs e)
        {
            // Devices, not waited for as the dialog is already closed
            _isClosed = true;
            _timer.Stop();
            _countdownCancellation?.Cancel();
            _cameraRecording = null;
            _audioRecording = null;
            _camera.Cancel();
            _microphone.Cancel();
            Interlocked.Exchange(ref _pendingFrame, null)?.Dispose();
            _currentFrame?.Dispose();
            _currentFrame = null;
            if (DialogResult != true)
                ClearResult();

            // Selections, used the next time the dialog is opened
            CaptureSelection.Camera = _selectedCamera?.Name ?? CaptureSelection.Camera;
            CaptureSelection.Microphone = _selectedMicrophone?.Name ?? CaptureSelection.Microphone;
            if (_options.CropWidth <= 0 || _options.CropHeight <= 0)
                _lastResolution = _selectedResolution;

            _lastCountdown = _selectedCountdown?.Seconds ?? 0;
            _lastIsMirrored = _isMirrored;
            base.OnClosed(e);
        }


        /// <summary>
        /// Updates the recording or playback time, a recording is stopped at the maximum duration.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void OnTimerTick(object sender, EventArgs e)
        {
            if (IsRecording)
            {
                var elapsed = Stopwatch.GetElapsedTime(Volatile.Read(ref _recordTimestamp));
                TimeText = FormatTime(elapsed, _recordLength);

                // An exact length is recorded a little past its end, so its last frame and audio have been captured
                if (elapsed >= (_isFixedLength ? _recordLength + FixedLengthMargin : _recordLength))
                    _ = StopRecordingAsync();
            }
            else if (IsReviewing)
            {
                TimeText = FormatTime(PlaybackControl.Position, _resultDuration);
            }
        }


        /// <summary>
        /// Handles the MediaEnded event of the PlaybackControl control, the recording is returned to the start.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RoutedEventArgs"/> instance containing the event data.</param>
        private void PlaybackControl_MediaEnded(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            PlaybackControl.Stop();
            PlaybackControl.Position = TimeSpan.FromMilliseconds(1);
            IsPlaying = false;
            TimeText = FormatTime(TimeSpan.Zero, _resultDuration);
        }


        /// <summary>
        /// Handles the MouseDown event of the PlaybackControl control, the recording is played or paused.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private async void PlaybackControl_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (CanPlay())
                await PlayAsync();
        }


        /// <summary>
        /// Formats a position in a recording, or the time recorded of the maximum duration.
        /// </summary>
        /// <param name="position">The position.</param>
        /// <param name="duration">The duration.</param>
        private static string FormatTime(TimeSpan position, TimeSpan duration)
        {
            if (position > duration)
                position = duration;

            return $"{position:mm\\:ss} / {duration:mm\\:ss}";
        }


        /// <summary>
        /// Gets the display level of a peak level, the square root lifts quiet audio that is too small to see on a linear scale.
        /// </summary>
        /// <param name="peakLevel">The peak level, from 0 to 1.</param>
        private static float GetLevel(float peakLevel)
        {
            return MathF.Sqrt(Math.Clamp(peakLevel, 0f, 1f));
        }


        /// <summary>
        /// Gets the levels of the whole of a recording.
        /// </summary>
        /// <param name="audio">The audio.</param>
        private static float[] GetLevels(AudioTensor audio)
        {
            var levels = new float[LevelCount];
            var samples = audio.Span;
            var samplesPerLevel = Math.Max(1, samples.Length / LevelCount);
            for (int i = 0; i < levels.Length; i++)
            {
                var peakLevel = 0f;
                var start = i * samplesPerLevel;
                var end = Math.Min(samples.Length, start + samplesPerLevel);
                for (int s = start; s < end; s++)
                {
                    peakLevel = Math.Max(peakLevel, Math.Abs(samples[s]));
                }
                levels[i] = GetLevel(Math.Min(peakLevel, 1f));
            }
            return levels;
        }


        /// <summary>
        /// A camera or microphone read on a background task, started and stopped one at a time.
        /// </summary>
        private sealed class CaptureTask
        {
            private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);
            private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
            private CancellationTokenSource _cancellation;
            private Task _task = Task.CompletedTask;

            public bool IsRunning => _cancellation != null && !_task.IsCompleted;


            /// <summary>
            /// Starts the device, a device that is already running is stopped first.
            /// </summary>
            /// <param name="capture">Reads the device until the token is cancelled.</param>
            /// <param name="starting">Called once the running device has stopped, before the device starts.</param>
            public async Task StartAsync(Func<CancellationToken, Task> capture, Action starting = default)
            {
                await _lock.WaitAsync();
                try
                {
                    await StopTaskAsync();
                    starting?.Invoke();
                    var cancellation = new CancellationTokenSource();
                    var stopToken = cancellation.Token;
                    _cancellation = cancellation;
                    _task = Task.Run(() => capture(stopToken));
                }
                finally
                {
                    _lock.Release();
                }
            }


            /// <summary>
            /// Stops the device and waits for it to stop.
            /// </summary>
            public async Task StopAsync()
            {
                await _lock.WaitAsync();
                try
                {
                    await StopTaskAsync();
                }
                finally
                {
                    _lock.Release();
                }
            }


            /// <summary>
            /// Stops the device without waiting for it to stop.
            /// </summary>
            public void Cancel()
            {
                try
                {
                    _cancellation?.Cancel();
                }
                catch (ObjectDisposedException) { }
            }


            /// <summary>
            /// Stops the task, a device that does not stop in time is left to stop on its own.
            /// </summary>
            private async Task StopTaskAsync()
            {
                var cancellation = _cancellation;
                var task = _task;
                _cancellation = null;
                _task = Task.CompletedTask;
                if (cancellation == null)
                    return;

                try
                {
                    await cancellation.CancelAsync();
                    await task.WaitAsync(StopTimeout);
                }
                catch (TimeoutException) { }
                finally
                {
                    cancellation.Dispose();
                }
            }
        }
    }


    public enum CaptureState
    {
        Starting = 0,
        Live = 1,
        Countdown = 2,
        Recording = 3,
        Processing = 4,
        Review = 5,
        Failed = 6
    }


    /// <summary>
    /// The options of a capture.
    /// </summary>
    public sealed record CaptureOptions
    {
        /// <summary>
        /// Gets the width of the image or the video frames, zero for the size of the camera.
        /// </summary>
        public int CropWidth { get; init; }

        /// <summary>
        /// Gets the height of the image or the video frames, zero for the size of the camera.
        /// </summary>
        public int CropHeight { get; init; }

        /// <summary>
        /// Gets how the camera is fitted to the crop size, the preview shows the camera as it is captured.
        /// </summary>
        public TensorStack.Common.ResizeMode ResizeMode { get; init; } = TensorStack.Common.ResizeMode.Crop;

        /// <summary>
        /// Gets the frame rate of a recorded video, zero for the frame rate of the camera.
        /// </summary>
        public float FrameRate { get; init; }

        /// <summary>
        /// Gets the exact number of frames of a recorded video, zero for any length.
        /// The recording stops itself once they are recorded, without a frame rate they are recorded at 30 frames a second.
        /// </summary>
        public int FrameCount { get; init; }

        /// <summary>
        /// Gets the exact length of a recording, zero for any length. The recording stops itself once it is reached.
        /// </summary>
        public TimeSpan Duration { get; init; }
        public int SampleRate { get; init; } = 48000;
        public int Channels { get; init; } = 1;

        /// <summary>
        /// Gets the length a recording of any length is stopped at, recordings are kept in memory until they are saved.
        /// </summary>
        public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Gets a value indicating whether audio is recorded with a video.
        /// </summary>
        public bool IsAudioEnabled { get; init; } = true;
    }


    /// <summary>
    /// A camera resolution.
    /// </summary>
    /// <param name="Width">The width.</param>
    /// <param name="Height">The height.</param>
    public sealed record CaptureResolution(int Width, int Height)
    {
        public string Name => $"{Width} x {Height}";
    }


    /// <summary>
    /// A countdown before a capture.
    /// </summary>
    /// <param name="Seconds">The seconds, zero for no countdown.</param>
    /// <param name="Name">The name.</param>
    public sealed record CaptureCountdown(int Seconds, string Name);
}
