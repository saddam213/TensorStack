// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Buffers;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Media.Video;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Dialogs
{
    /// <summary>
    /// Interaction logic for CropVideoDialog.xaml
    /// </summary>
    public partial class CropVideoDialog : DialogControl
    {
        private const double MaxPreviewWidth = 640;
        private const double MaxPreviewHeight = 420;
        private const double MaxPreviewScale = 4;
        private const double MaxDecodeScale = 2;
        private const int ThumbnailHeight = 96;
        private const int MinThumbnails = 4;
        private const int MaxThumbnails = 40;
        private const string TimeFormat = "mm\\:ss\\.ff";
        private static readonly TimeSpan AudioStartTimeout = TimeSpan.FromMilliseconds(500);

        private readonly SemaphoreSlim _previewSignal = new SemaphoreSlim(0);
        private readonly ClipAudioPlayer _audioPlayer;
        private CropVideoState _state;
        private VideoInputStream _videoStream;
        private VideoSequence _videoSequence;
        private CancellationTokenSource _previewCancellation;
        private CancellationTokenSource _saveCancellation;
        private WriteableBitmap _previewSource;
        private PreviewFrame _pendingFrame;
        private VideoInputStream _resultStream;
        private VideoInput _resultVideo;
        private VideoClip _resultClip;
        private Rect _cropArea = Rect.Empty;
        private string _resultFile;
        private string _message;
        private string _statusMessage;
        private double _previewWidth = MaxPreviewWidth;
        private double _previewHeight = MaxPreviewWidth * 9 / 16;
        private double _audioSeconds;
        private float _sourceFrameRate;
        private float _clipFrameRate;
        private long _playTimestamp;
        private long _audioTimestamp;
        private int _sourceWidth;
        private int _sourceHeight;
        private int _sourceFrameCount;
        private int _clipWidth;
        private int _clipHeight;
        private int _clipFrameCount = 1;
        private int _clipPosition;
        private int _startFrame;
        private int _endFrame;
        private int _thumbnailCount = 1;
        private int _requestedFrame = -1;
        private int _isPreviewQueued;
        private bool _hasAudio;
        private bool _isAudioEnabled;
        private bool _isAudioStarting;
        private bool _isFixedLength;
        private bool _isCropEnabled;
        private bool _isPlaying;
        private bool _isClosed;

        /// <summary>
        /// Initializes a new instance of the <see cref="CropVideoDialog"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public CropVideoDialog(IUIConfiguration configuration)
        {
            Settings = configuration;
            Progress = new ProgressInfo();
            Thumbnails = new ObservableCollection<BitmapSource>();
            _audioPlayer = new ClipAudioPlayer(configuration);
            SaveCommand = new AsyncRelayCommand(SaveAsync, CanExecuteSave);
            CancelCommand = new AsyncRelayCommand(CancelAsync, CanExecuteCancel);
            PlayCommand = new AsyncRelayCommand(PlayAsync, CanPlay);
            ResetCommand = new AsyncRelayCommand(ResetAsync, CanReset);
            InputBindings.Add(new KeyBinding(PlayCommand, Key.Space, ModifierKeys.None));
            InitializeComponent();
        }

        public IUIConfiguration Settings { get; }
        public ProgressInfo Progress { get; }
        public AsyncRelayCommand SaveCommand { get; }
        public AsyncRelayCommand CancelCommand { get; }
        public AsyncRelayCommand PlayCommand { get; }
        public AsyncRelayCommand ResetCommand { get; }
        public ObservableCollection<BitmapSource> Thumbnails { get; }

        public bool IsLoading => _state == CropVideoState.Loading;
        public bool IsReady => _state == CropVideoState.Ready;
        public bool IsProcessing => _state == CropVideoState.Processing;
        public bool IsFailed => _state == CropVideoState.Failed;
        public bool IsBusy => IsLoading || IsProcessing;
        public bool IsPlaceholderVisible => _previewSource == null || IsFailed;
        public bool IsCropVisible => _isCropEnabled && _previewSource != null && !IsFailed;
        public bool IsCropEnabled => _isCropEnabled;
        public bool IsFixedLength => _isFixedLength;
        public bool HasAudio => _hasAudio;
        public int SourceWidth => _sourceWidth;
        public int SourceHeight => _sourceHeight;
        public int SourceFrameCount => _sourceFrameCount;
        public float SourceFrameRate => _sourceFrameRate;
        public int ClipWidth => _clipWidth;
        public int ClipHeight => _clipHeight;
        public int ClipFrameCount => _clipFrameCount;
        public int ClipFrameLast => Math.Max(0, _clipFrameCount - 1);
        public float ClipFrameRate => _clipFrameRate;
        public int ThumbnailCount => _thumbnailCount;
        public double CropAspectRatio => _clipHeight > 0 ? (double)_clipWidth / _clipHeight : 0;
        public int SelectionStart => _startFrame;
        public int SelectionEnd => _endFrame;
        public int SourcePosition => GetSourceFrame(_clipPosition);
        public string SourceText => GetFormatText(_sourceWidth, _sourceHeight, _sourceFrameRate);
        public string SourceLengthText => GetLengthText(_sourceFrameCount, _sourceFrameRate);
        public string ClipText => GetFormatText(_clipWidth, _clipHeight, _clipFrameRate);
        public string ClipLengthText => GetLengthText(_clipFrameCount, _clipFrameRate);
        public string CropText => _cropArea.IsEmpty ? null : $"{Math.Round(_cropArea.Width)} x {Math.Round(_cropArea.Height)}";
        public string SelectionStartText => GetTimeText(_startFrame, _sourceFrameRate);
        public string SelectionEndText => GetTimeText(_endFrame, _sourceFrameRate);
        public string PositionText => $"{GetTimeText(_clipPosition, _clipFrameRate)} / {GetTimeText(_clipFrameCount, _clipFrameRate)}";

        /// <summary>
        /// Gets the clip that was created: the section, area, size and frame rate, null if the dialog was cancelled.
        /// </summary>
        public VideoClip ResultClip => _resultClip;

        /// <summary>
        /// Gets the file the clip was saved to in the temporary directory, null if the dialog was cancelled.
        /// </summary>
        public string ResultFile => _resultFile;

        public CropVideoState State
        {
            get { return _state; }
            private set
            {
                if (!SetProperty(ref _state, value))
                    return;

                NotifyPropertyChanged(nameof(IsLoading));
                NotifyPropertyChanged(nameof(IsReady));
                NotifyPropertyChanged(nameof(IsProcessing));
                NotifyPropertyChanged(nameof(IsFailed));
                NotifyPropertyChanged(nameof(IsBusy));
                NotifyPropertyChanged(nameof(IsPlaceholderVisible));
                NotifyPropertyChanged(nameof(IsCropVisible));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public WriteableBitmap PreviewSource
        {
            get { return _previewSource; }
            private set
            {
                SetProperty(ref _previewSource, value);
                NotifyPropertyChanged(nameof(IsPlaceholderVisible));
                NotifyPropertyChanged(nameof(IsCropVisible));
            }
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

        /// <summary>
        /// Gets or sets the area of the picture the clip is made from, in pixels of the video.
        /// </summary>
        public Rect CropArea
        {
            get { return _cropArea; }
            set
            {
                if (!SetProperty(ref _cropArea, value))
                    return;

                NotifyPropertyChanged(nameof(CropText));
                UpdateStatus();
            }
        }

        /// <summary>
        /// Gets or sets the frame of the clip that is shown.
        /// </summary>
        public int ClipPosition
        {
            get { return _clipPosition; }
            set
            {
                if (value == _clipPosition)
                    return;

                SetClipPosition(value);
                if (_isPlaying)
                    StartClock(_clipPosition);
            }
        }

        public bool IsAudioEnabled
        {
            get { return _isAudioEnabled; }
            set
            {
                if (!SetProperty(ref _isAudioEnabled, value))
                    return;

                // The clip is played as it is made, with or without its audio
                if (_isPlaying)
                    StartClock(_clipPosition);
            }
        }

        public bool IsPlaying
        {
            get { return _isPlaying; }
            private set { SetProperty(ref _isPlaying, value); }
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


        /// <summary>
        /// Shows the dialog to make a clip of a video file: a section of it, cropped to the size, frame rate and frame count of the options.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="options">The options, the clip the video is cropped to, null for the defaults.</param>
        /// <returns><c>true</c> if a clip was created, it is read with <see cref="GetVideoStreamResult"/>.</returns>
        public Task<bool> ShowDialogAsync(VideoInputStream video, CropVideoOptions options = default)
        {
            ArgumentNullException.ThrowIfNull(video);
            _videoStream = video;
            Initialize(video.Width, video.Height, video.FrameRate, video.FrameCount, video.HasAudio, options);
            return ShowDialogAsync();
        }


        /// <summary>
        /// Shows the dialog to make a clip of a video (in-memory): a section of it, cropped to the size, frame rate and frame count of the options.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="options">The options, the clip the video is cropped to, null for the defaults.</param>
        /// <returns><c>true</c> if a clip was created, it is read with <see cref="GetVideoResult"/>.</returns>
        public Task<bool> ShowDialogAsync(VideoInput video, CropVideoOptions options = default)
        {
            ArgumentNullException.ThrowIfNull(video);
            _videoSequence = video;
            Initialize(video.Width, video.Height, video.FrameRate, video.FrameCount, video.HasAudio, options);
            return ShowDialogAsync();
        }


        /// <summary>
        /// Moves the clip to the history folder, a clip is a new creation that is kept when the temporary folder is cleared.
        /// </summary>
        /// <returns>The file of the clip, null if there is no clip.</returns>
        public string MoveResultToHistory()
        {
            _resultFile = Settings.MoveToHistory(_resultFile, "Crop");
            return _resultFile;
        }


        /// <summary>
        /// Gets the clip as a video file in the temporary directory, null if the dialog was cancelled.
        /// </summary>
        public VideoInputStream GetVideoStreamResult()
        {
            return _resultStream;
        }


        /// <summary>
        /// Gets the clip as a VideoSequence (in-memory) with its audio, null if the dialog was cancelled or the video was a file.
        /// The source file of the clip is the file it was saved to in the temporary directory.
        /// </summary>
        public VideoInput GetVideoResult()
        {
            return _resultVideo;
        }


        /// <summary>
        /// Sets the video and the clip it is cropped to, before the dialog is shown so it opens at the size of the video.
        /// </summary>
        /// <param name="width">The width of the video.</param>
        /// <param name="height">The height of the video.</param>
        /// <param name="frameRate">The frame rate of the video.</param>
        /// <param name="frameCount">The frame count of the video.</param>
        /// <param name="hasAudio">if set to <c>true</c> the video has audio.</param>
        /// <param name="options">The options, null for the defaults.</param>
        private void Initialize(int width, int height, float frameRate, int frameCount, bool hasAudio, CropVideoOptions options)
        {
            var cropOptions = options ?? new CropVideoOptions();
            _sourceWidth = width;
            _sourceHeight = height;
            _sourceFrameRate = frameRate;
            _sourceFrameCount = frameCount;
            _hasAudio = hasAudio;
            _isAudioEnabled = hasAudio && cropOptions.IsAudioEnabled;
            _state = CropVideoState.Loading;
            _message = Default.LoadingVideo;
            if (width <= 0 || height <= 0 || frameCount <= 0 || !(frameRate > 0) || float.IsInfinity(frameRate))
            {
                // Nothing to crop, the dialog shows why
                _clipFrameRate = 1;
                _sourceFrameRate = 1;
                _sourceFrameCount = 0;
                _state = CropVideoState.Failed;
                _message = Errors.VideoLoadFailed;
                NotifyPropertyChanged(string.Empty);
                return;
            }

            // Clip, a size with only a width or a height keeps the shape of the video
            _clipFrameRate = cropOptions.FrameRate > 0 ? cropOptions.FrameRate : frameRate;
            _isCropEnabled = cropOptions.Width > 0 || cropOptions.Height > 0;
            (_clipWidth, _clipHeight) = new VideoClip { Width = Math.Max(0, cropOptions.Width), Height = Math.Max(0, cropOptions.Height) }.GetSize(width, height);

            // Section, a clip of an exact length starts at the start of the video and a clip of any length is the whole video
            _isFixedLength = cropOptions.FrameCount > 0;
            _clipFrameCount = _isFixedLength ? cropOptions.FrameCount : 1;
            SetSelection(0, frameCount);

            // Preview, the video is shown whole inside the largest preview
            var scale = Math.Min(MaxPreviewScale, Math.Min(MaxPreviewWidth / width, MaxPreviewHeight / height));
            _previewWidth = Math.Max(1, Math.Round(width * scale));
            _previewHeight = Math.Max(1, Math.Round(height * scale));

            // The bindings were read when the dialog was created, before the video was known
            NotifyPropertyChanged(string.Empty);
        }


        /// <summary>
        /// Opens the video once the dialog is loaded.
        /// </summary>
        protected override async void OnLoaded()
        {
            base.OnLoaded();
            await StartAsync();
        }


        /// <summary>
        /// Opens the video and shows its first frame, the film strip is filled as its frames are read.
        /// </summary>
        private async Task StartAsync()
        {
            if (IsFailed || (_videoStream == null && _videoSequence == null))
                return;

            try
            {
                // Size, frames are read at the size they are shown
                var dpiScale = Math.Clamp(VisualTreeHelper.GetDpi(this).DpiScaleX, 1, MaxDecodeScale);
                var decodeScale = Math.Min(1, Math.Min(_previewWidth * dpiScale / _sourceWidth, _previewHeight * dpiScale / _sourceHeight));
                var decodeWidth = Math.Max(1, (int)Math.Round(_sourceWidth * decodeScale));
                var decodeHeight = Math.Max(1, (int)Math.Round(_sourceHeight * decodeScale));

                // Film strip, as many frames as fill its width
                UpdateLayout();
                var thumbnailWidth = Math.Max(1, (int)Math.Round((double)ThumbnailHeight * _sourceWidth / _sourceHeight));
                var stripWidth = TimelineControl.ActualWidth > 0 ? TimelineControl.ActualWidth : _previewWidth;
                var stripHeight = TimelineControl.ActualHeight > 0 ? TimelineControl.ActualHeight : ThumbnailHeight / 2;
                _thumbnailCount = Math.Clamp((int)Math.Ceiling(stripWidth / (stripHeight * _sourceWidth / _sourceHeight)), MinThumbnails, MaxThumbnails);
                NotifyPropertyChanged(nameof(ThumbnailCount));

                // Readers, the preview and the film strip each read the video on their own
                var cancellation = new CancellationTokenSource();
                var stopToken = cancellation.Token;
                _previewCancellation = cancellation;
                var previewReader = await Task.Run(CreateReader);
                if (_isClosed)
                {
                    previewReader.Dispose();
                    return;
                }

                var thumbnailCount = _thumbnailCount;
                _ = Task.Run(() => RunPreviewAsync(previewReader, decodeWidth, decodeHeight, stopToken));
                _ = Task.Run(() => RunThumbnailsAsync(thumbnailCount, thumbnailWidth, ThumbnailHeight, stopToken));
                RequestFrame(GetSourceFrame(_clipPosition));

                // Audio, played with the clip once it is open
                _ = StartAudioPlayerAsync(stopToken);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CropVideoDialog] Failed to open video: {ex.Message}");
                ShowFailure(Errors.VideoLoadFailed);
            }
        }


        /// <summary>
        /// Creates a reader of the frames of the video.
        /// </summary>
        private VideoFrameReader CreateReader()
        {
            return _videoStream != null
                ? new VideoFrameReader(_videoStream)
                : new VideoFrameReader(_videoSequence);
        }


        /// <summary>
        /// Reads the frames that are asked for on a background thread until stopped, a frame that is asked for while another is read replaces it.
        /// </summary>
        /// <param name="frameReader">The reader, it is closed when the preview stops.</param>
        /// <param name="width">The width frames are read at.</param>
        /// <param name="height">The height frames are read at.</param>
        /// <param name="stopToken">The token that stops the preview.</param>
        private async Task RunPreviewAsync(VideoFrameReader frameReader, int width, int height, CancellationToken stopToken)
        {
            try
            {
                using (frameReader)
                {
                    var hasFrame = false;
                    while (true)
                    {
                        await _previewSignal.WaitAsync(stopToken).ConfigureAwait(false);
                        var frameIndex = Interlocked.Exchange(ref _requestedFrame, -1);
                        if (frameIndex < 0)
                            continue;

                        // A frame that can't be read leaves the last frame shown, a video with no frame to show has failed
                        var frame = new PreviewFrame(width, height);
                        if (!frameReader.ReadFrame(frameIndex, width, height, frame.Pixels))
                        {
                            frame.Dispose();
                            if (!hasFrame)
                                throw new Exception("Failed to read video frames.");

                            continue;
                        }

                        // The newest frame replaces a frame the preview has not shown yet
                        hasFrame = true;
                        Interlocked.Exchange(ref _pendingFrame, frame)?.Dispose();
                        if (Interlocked.Exchange(ref _isPreviewQueued, 1) == 0)
                            _ = Dispatcher.InvokeAsync(UpdatePreview, DispatcherPriority.Normal);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _ = Dispatcher.InvokeAsync(() => OnPreviewFailed(ex));
            }
        }


        /// <summary>
        /// Reads the frames of the film strip on a background thread, spread evenly over the video.
        /// </summary>
        /// <param name="count">The number of frames.</param>
        /// <param name="width">The width frames are read at.</param>
        /// <param name="height">The height frames are read at.</param>
        /// <param name="stopToken">The token that stops the film strip.</param>
        private async Task RunThumbnailsAsync(int count, int width, int height, CancellationToken stopToken)
        {
            try
            {
                var stride = width * VideoFrameReader.BytesPerPixel;
                using (var frameReader = CreateReader())
                {
                    for (int i = 0; i < count; i++)
                    {
                        stopToken.ThrowIfCancellationRequested();

                        // The frame in the middle of the part of the video the picture stands for.
                        // A frame that can't be decoded is left black, the pictures after it keep their place.
                        var frameIndex = (int)((i + 0.5) * _sourceFrameCount / count);
                        var pixels = new byte[stride * height];
                        frameReader.ReadFrame(frameIndex, width, height, pixels);

                        var thumbnail = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
                        thumbnail.Freeze();
                        await Dispatcher.InvokeAsync(() => AddThumbnail(thumbnail, stopToken), DispatcherPriority.Background);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // The film strip is only a guide, the section can be chosen without it
                Debug.WriteLine($"[CropVideoDialog] Failed to read film strip: {ex.Message}");
            }
        }


        /// <summary>
        /// Adds a picture to the film strip.
        /// </summary>
        /// <param name="thumbnail">The picture.</param>
        /// <param name="stopToken">The token that stops the film strip.</param>
        private void AddThumbnail(BitmapSource thumbnail, CancellationToken stopToken)
        {
            if (!_isClosed && !IsFailed && !stopToken.IsCancellationRequested)
                Thumbnails.Add(thumbnail);
        }


        /// <summary>
        /// Asks for a frame of the video to be shown.
        /// </summary>
        /// <param name="frameIndex">The frame.</param>
        private void RequestFrame(int frameIndex)
        {
            if (_previewCancellation == null || _isClosed)
                return;

            Interlocked.Exchange(ref _requestedFrame, frameIndex);
            if (_previewSignal.CurrentCount == 0)
                _previewSignal.Release();
        }


        /// <summary>
        /// Shows the newest frame.
        /// </summary>
        private void UpdatePreview()
        {
            Interlocked.Exchange(ref _isPreviewQueued, 0);
            using (var frame = Interlocked.Exchange(ref _pendingFrame, null))
            {
                if (frame == null || _isClosed)
                    return;

                if (_previewSource == null || _previewSource.PixelWidth != frame.Width || _previewSource.PixelHeight != frame.Height)
                    PreviewSource = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null);

                _previewSource.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Buffer, frame.Stride, 0);
                if (IsLoading)
                {
                    Message = null;
                    State = CropVideoState.Ready;
                    UpdateStatus();
                }
            }
        }


        /// <summary>
        /// Called when the video can't be read.
        /// </summary>
        /// <param name="exception">The exception.</param>
        private void OnPreviewFailed(Exception exception)
        {
            if (_isClosed)
                return;

            Debug.WriteLine($"[CropVideoDialog] Failed to read video: {exception.Message}");
            ShowFailure(Errors.VideoLoadFailed);
        }


        /// <summary>
        /// Shows a failure in place of the preview.
        /// </summary>
        /// <param name="message">The message.</param>
        private void ShowFailure(string message)
        {
            StopPlayback();
            StatusMessage = null;
            Message = message;
            State = CropVideoState.Failed;
        }


        /// <summary>
        /// Shows a notice when the clip is longer than the video, or the area it is made from is smaller than the clip.
        /// </summary>
        private void UpdateStatus()
        {
            if (!IsReady)
                return;

            if (GetSourceFrame(_clipFrameCount - 1) < GetSourceFrameOffset(_clipFrameCount - 1) + _startFrame)
                StatusMessage = Default.VideoShorterThanClip;
            else if (_isCropEnabled && !_cropArea.IsEmpty && Math.Round(_cropArea.Width) < _clipWidth)
                StatusMessage = Default.CropAreaScaledUp;
            else
                StatusMessage = null;
        }


        /// <summary>
        /// Gets the clip for the section and area that are selected.
        /// </summary>
        private VideoClip GetClip()
        {
            var clip = new VideoClip
            {
                StartFrame = _startFrame,
                FrameCount = _clipFrameCount,
                FrameRate = _clipFrameRate,
                Width = _clipWidth,
                Height = _clipHeight,
                IsAudioEnabled = _isAudioEnabled
            };
            if (!_isCropEnabled || _cropArea.IsEmpty)
                return clip;

            // Area, in whole pixels inside the video
            var width = Math.Clamp((int)Math.Round(_cropArea.Width), 1, _sourceWidth);
            var height = Math.Clamp((int)Math.Round(_cropArea.Height), 1, _sourceHeight);
            return clip with
            {
                CropX = Math.Clamp((int)Math.Round(_cropArea.X), 0, _sourceWidth - width),
                CropY = Math.Clamp((int)Math.Round(_cropArea.Y), 0, _sourceHeight - height),
                CropWidth = width,
                CropHeight = height
            };
        }


        /// <summary>
        /// Gets the frames of the video from the start of the section to a frame of the clip.
        /// </summary>
        /// <param name="clipFrame">The frame of the clip.</param>
        private int GetSourceFrameOffset(int clipFrame)
        {
            return (int)Math.Round(clipFrame * (double)_sourceFrameRate / _clipFrameRate, MidpointRounding.AwayFromZero);
        }


        /// <summary>
        /// Gets the frame of the video a frame of the clip is taken from, the frame the clip is made with.
        /// </summary>
        /// <param name="clipFrame">The frame of the clip.</param>
        private int GetSourceFrame(int clipFrame)
        {
            if (_sourceFrameCount <= 0)
                return 0;

            return new VideoClip { StartFrame = _startFrame, FrameRate = _clipFrameRate }.GetSourceFrame(clipFrame, _sourceFrameRate, _sourceFrameCount);
        }


        /// <summary>
        /// Sets the section of the video the clip is made from.
        /// A clip of an exact length is moved, a clip of any length takes its length from the section.
        /// </summary>
        /// <param name="startFrame">The first frame of the section.</param>
        /// <param name="endFrame">The frame after the last frame of the section.</param>
        /// <param name="isEndShown">if set to <c>true</c> the last frame of the clip is shown, the first frame otherwise.</param>
        private void SetSelection(int startFrame, int endFrame, bool isEndShown = false)
        {
            if (_isFixedLength)
            {
                // The section ends at the last frame the clip is made with, a video shorter than the clip is all of it
                var lastFrameOffset = GetSourceFrameOffset(_clipFrameCount - 1);
                _startFrame = Math.Clamp(startFrame, 0, Math.Max(0, _sourceFrameCount - 1 - lastFrameOffset));
                _endFrame = Math.Min(_sourceFrameCount, _startFrame + lastFrameOffset + 1);
            }
            else
            {
                _startFrame = Math.Clamp(startFrame, 0, Math.Max(0, _sourceFrameCount - 1));
                _endFrame = Math.Clamp(endFrame, _startFrame + 1, Math.Max(_startFrame + 1, _sourceFrameCount));
                var sectionFrames = _endFrame - _startFrame;
                _clipFrameCount = Math.Max(1, (int)Math.Round(sectionFrames * (double)_clipFrameRate / _sourceFrameRate, MidpointRounding.AwayFromZero));
                while (_clipFrameCount > 1 && GetSourceFrameOffset(_clipFrameCount - 1) >= sectionFrames)
                    _clipFrameCount--;
            }

            NotifyPropertyChanged(nameof(SelectionStart));
            NotifyPropertyChanged(nameof(SelectionEnd));
            NotifyPropertyChanged(nameof(SelectionStartText));
            NotifyPropertyChanged(nameof(SelectionEndText));
            NotifyPropertyChanged(nameof(ClipFrameCount));
            NotifyPropertyChanged(nameof(ClipFrameLast));
            NotifyPropertyChanged(nameof(ClipLengthText));
            UpdateStatus();

            // Position, the clip is played from its start
            SetClipPosition(isEndShown && !_isPlaying ? _clipFrameCount - 1 : 0);
            if (_isPlaying)
                StartClock(_clipPosition);
        }


        /// <summary>
        /// Sets the frame of the clip that is shown.
        /// </summary>
        /// <param name="clipFrame">The frame of the clip.</param>
        private void SetClipPosition(int clipFrame)
        {
            _clipPosition = Math.Clamp(clipFrame, 0, Math.Max(0, _clipFrameCount - 1));
            NotifyPropertyChanged(nameof(ClipPosition));
            NotifyPropertyChanged(nameof(SourcePosition));
            NotifyPropertyChanged(nameof(PositionText));
            RequestFrame(GetSourceFrame(_clipPosition));
        }


        /// <summary>
        /// Plays or pauses the clip.
        /// </summary>
        private Task PlayAsync()
        {
            if (_isPlaying)
            {
                StopPlayback();
                return Task.CompletedTask;
            }

            // Played again from the start when it is at the end
            if (_clipPosition >= _clipFrameCount - 1)
                SetClipPosition(0);

            IsPlaying = true;
            StartClock(_clipPosition);
            CompositionTarget.Rendering += OnRendering;
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether the clip can be played.
        /// </summary>
        private bool CanPlay()
        {
            return IsReady;
        }


        /// <summary>
        /// Pauses the clip.
        /// </summary>
        private void StopPlayback()
        {
            if (!_isPlaying)
                return;

            CompositionTarget.Rendering -= OnRendering;
            IsPlaying = false;
            _audioPlayer.Pause();
        }


        /// <summary>
        /// Starts the clock the clip is played by at a frame of the clip, the audio is played from the same time.
        /// </summary>
        /// <param name="clipFrame">The frame of the clip.</param>
        private void StartClock(int clipFrame)
        {
            var clipSeconds = clipFrame / (double)_clipFrameRate;
            _playTimestamp = Stopwatch.GetTimestamp() - (long)(clipSeconds * Stopwatch.Frequency);
            _isAudioStarting = false;
            if (!_audioPlayer.IsOpen)
                return;

            // No audio to play, the clip is made without it or starts after it ends
            var audioSeconds = _startFrame / (double)_sourceFrameRate + clipSeconds;
            if (!_isAudioEnabled || audioSeconds >= _audioPlayer.Duration.TotalSeconds)
            {
                _audioPlayer.Pause();
                return;
            }

            // Audio, the clip waits for it to start so they play in time
            _audioPlayer.Play(TimeSpan.FromSeconds(audioSeconds));
            _audioSeconds = audioSeconds;
            _audioTimestamp = Stopwatch.GetTimestamp();
            _isAudioStarting = true;
        }


        /// <summary>
        /// Starts the clock from the time of the audio once the audio is heard, the audio takes a moment to start after it is moved.
        /// </summary>
        /// <returns><c>true</c> if the clock is running, <c>false</c> while the clip waits for the audio.</returns>
        private bool StartAudioClock()
        {
            if (!_isAudioStarting)
                return true;

            // Audio that does not start is not waited for
            var audioSeconds = _audioPlayer.Position.TotalSeconds;
            var isAudioStarted = audioSeconds > _audioSeconds;
            if (!isAudioStarted && Stopwatch.GetElapsedTime(_audioTimestamp) < AudioStartTimeout)
                return false;

            _isAudioStarting = false;
            var clipSeconds = isAudioStarted
                ? audioSeconds - _startFrame / (double)_sourceFrameRate
                : _clipPosition / (double)_clipFrameRate;
            _playTimestamp = Stopwatch.GetTimestamp() - (long)(clipSeconds * Stopwatch.Frequency);
            return true;
        }


        /// <summary>
        /// Opens the audio of the video so it is heard while the clip is played, a video file only.
        /// The clip is played without sound until the audio is open, and if it can't be opened.
        /// </summary>
        /// <param name="stopToken">The token that stops the video.</param>
        private async Task StartAudioPlayerAsync(CancellationToken stopToken)
        {
            if (!_hasAudio || _videoStream == null || _isClosed)
                return;

            // The clip is already playing, the audio joins it
            if (await _audioPlayer.OpenAsync(_videoStream.SourceFile, stopToken: stopToken) && _isPlaying)
                StartClock(_clipPosition);
        }


        /// <summary>
        /// Closes the audio of the video so its file is released, the copy of the audio is deleted.
        /// </summary>
        private void CloseAudioPlayer()
        {
            _isAudioStarting = false;
            _audioPlayer.Close();
        }


        /// <summary>
        /// Shows the frame of the clip for the time it has played, the clip is played again when it ends.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void OnRendering(object sender, EventArgs e)
        {
            if (!_isPlaying || !StartAudioClock())
                return;

            var clipFrame = (int)(Stopwatch.GetElapsedTime(_playTimestamp).TotalSeconds * _clipFrameRate);
            if (clipFrame >= _clipFrameCount)
            {
                clipFrame = 0;
                StartClock(0);
            }

            if (clipFrame != _clipPosition)
                SetClipPosition(clipFrame);
        }


        /// <summary>
        /// Resets the area of the picture the clip is made from.
        /// </summary>
        private Task ResetAsync()
        {
            CropControl.Reset();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether the area of the picture can be reset.
        /// </summary>
        private bool CanReset()
        {
            return IsReady && _isCropEnabled;
        }


        /// <summary>
        /// Stops the preview, the film strip and the audio.
        /// </summary>
        private void StopVideo()
        {
            _isClosed = true;
            StopPlayback();
            CloseAudioPlayer();
            try
            {
                _saveCancellation?.Cancel();
            }
            catch (ObjectDisposedException) { }

            var cancellation = _previewCancellation;
            _previewCancellation = null;
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }
            Interlocked.Exchange(ref _pendingFrame, null)?.Dispose();
        }


        /// <summary>
        /// Creates the clip and closes the dialog.
        /// </summary>
        protected override async Task SaveAsync()
        {
            if (!IsReady)
                return;

            var clip = GetClip();
            var clipFile = FileHelper.RandomFileName(Settings.DirectoryTemp, "mp4");
            try
            {
                StopPlayback();
                Message = Default.CreatingClip;
                Progress.Update(0, clip.FrameCount);
                State = CropVideoState.Processing;
                using (var cancellation = new CancellationTokenSource())
                {
                    _saveCancellation = cancellation;
                    var progress = new Progress<int>(frame => Progress.Update(frame, clip.FrameCount, $"{frame} / {clip.FrameCount}"));
                    if (_videoStream != null)
                    {
                        // File, the frames are written as they are read
                        _resultStream = await _videoStream.CreateClipAsync(clipFile, clip, progress, cancellation.Token);
                    }
                    else
                    {
                        // Video (in-memory), the clip is saved so it has a file like a video that is loaded
                        var videoSequence = await _videoSequence.GetClipAsync(clip, progress, cancellation.Token);
                        var videoInput = new VideoInput(clipFile, videoSequence);
                        await videoInput.SaveAsync(clipFile, cancellation.Token);
                        _resultStream = await VideoInputStream.CreateAsync(clipFile);
                        _resultVideo = videoInput;
                    }
                }

                // The dialog was closed while the clip was created
                if (_isClosed)
                {
                    ClearResult(clipFile);
                    return;
                }

                // Result
                _resultClip = clip;
                _resultFile = clipFile;
                await base.SaveAsync();
            }
            catch (OperationCanceledException)
            {
                ClearResult(clipFile);
                if (!_isClosed)
                    ShowReady();
            }
            catch (Exception ex)
            {
                ClearResult(clipFile);
                if (_isClosed)
                    return;

                Debug.WriteLine($"[CropVideoDialog] Failed to create clip: {ex.Message}");
                ShowReady();
                await DialogService.ShowErrorAsync(Errors.CropErrorTitle, ex.Message);
            }
            finally
            {
                _saveCancellation = null;
            }
        }


        /// <summary>
        /// Determines whether there is a clip to create.
        /// </summary>
        protected override bool CanExecuteSave()
        {
            return IsReady;
        }


        /// <summary>
        /// Shows the video again after the clip could not be created.
        /// </summary>
        private void ShowReady()
        {
            Progress.Clear();
            Message = null;
            State = CropVideoState.Ready;
            UpdateStatus();
        }


        /// <summary>
        /// Clears the clip, its file is deleted.
        /// </summary>
        /// <param name="clipFile">The file of the clip.</param>
        private void ClearResult(string clipFile)
        {
            FileHelper.QueueDeleteFile(clipFile);
            _resultStream = null;
            _resultVideo = null;
            _resultClip = null;
            _resultFile = null;
        }


        /// <summary>
        /// Stops the clip being created, or closes the dialog when none is.
        /// </summary>
        protected override async Task CancelAsync()
        {
            if (IsProcessing)
            {
                try
                {
                    _saveCancellation?.Cancel();
                }
                catch (ObjectDisposedException) { }
                return;
            }

            StopVideo();
            await base.CancelAsync();
        }


        /// <summary>
        /// Closes the dialog, a clip that is being created is stopped.
        /// </summary>
        protected override async Task CloseAsync()
        {
            StopVideo();
            await base.CloseAsync();
        }


        /// <summary>
        /// Stops the video when the dialog is closed, however it was closed.
        /// </summary>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected override void OnClosed(EventArgs e)
        {
            StopVideo();
            if (DialogResult != true && _resultFile != null)
                ClearResult(_resultFile);

            base.OnClosed(e);
        }


        /// <summary>
        /// Handles the RangeChanged event of the TimelineControl control, the section of the video is changed.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void TimelineControl_RangeChanged(object sender, EventArgs e)
        {
            var startFrame = (int)Math.Round(TimelineControl.RangeStart);
            var endFrame = (int)Math.Round(TimelineControl.RangeEnd);

            // The end of the section is shown while it is dragged
            var isEndShown = !_isFixedLength && startFrame == _startFrame && endFrame != _endFrame;
            SetSelection(startFrame, endFrame, isEndShown);
        }


        /// <summary>
        /// Formats the size and frame rate of a video.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="frameRate">The frame rate.</param>
        private static string GetFormatText(int width, int height, float frameRate)
        {
            return $"{width} x {height} @ {frameRate:0.##} fps";
        }


        /// <summary>
        /// Formats the frame count and length of a video.
        /// </summary>
        /// <param name="frameCount">The frame count.</param>
        /// <param name="frameRate">The frame rate.</param>
        private static string GetLengthText(int frameCount, float frameRate)
        {
            return $"{frameCount} {Default.Frames}, {GetTimeText(frameCount, frameRate)}";
        }


        /// <summary>
        /// Formats the time of a frame.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="frameRate">The frame rate.</param>
        private static string GetTimeText(int frame, float frameRate)
        {
            var time = frameRate > 0 ? TimeSpan.FromSeconds(frame / (double)frameRate) : TimeSpan.Zero;
            return time.ToString(time.TotalHours >= 1 ? "h\\:" + TimeFormat : TimeFormat);
        }


        /// <summary>
        /// A frame of the preview, the pixels are BGR24 in a pooled buffer that is returned when the frame is disposed.
        /// </summary>
        private sealed class PreviewFrame : IDisposable
        {
            private byte[] _buffer;

            /// <summary>
            /// Initializes a new instance of the <see cref="PreviewFrame"/> class.
            /// </summary>
            /// <param name="width">The width.</param>
            /// <param name="height">The height.</param>
            public PreviewFrame(int width, int height)
            {
                Width = width;
                Height = height;
                _buffer = ArrayPool<byte>.Shared.Rent(checked(width * height * VideoFrameReader.BytesPerPixel));
            }

            public int Width { get; }
            public int Height { get; }
            public int Stride => Width * VideoFrameReader.BytesPerPixel;
            public byte[] Buffer => _buffer;
            public Span<byte> Pixels => _buffer.AsSpan(0, Stride * Height);


            /// <summary>
            /// Returns the pixel buffer to the pool.
            /// </summary>
            public void Dispose()
            {
                // Only ever returned once, a buffer returned twice would be handed to two frames
                var buffer = Interlocked.Exchange(ref _buffer, null);
                if (buffer != null)
                    ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }


    public enum CropVideoState
    {
        Loading = 0,
        Ready = 1,
        Processing = 2,
        Failed = 3
    }


    /// <summary>
    /// The options of a video crop: the clip the video is cropped to, for the model that receives it.
    /// </summary>
    public sealed record CropVideoOptions
    {
        /// <summary>
        /// Gets the width of the clip, zero for the width of the video.
        /// An area of the shape of the clip is chosen in the video and scaled to the size.
        /// </summary>
        public int Width { get; init; }

        /// <summary>
        /// Gets the height of the clip, zero for the height of the video.
        /// </summary>
        public int Height { get; init; }

        /// <summary>
        /// Gets the frame rate of the clip, zero for the frame rate of the video.
        /// </summary>
        public float FrameRate { get; init; }

        /// <summary>
        /// Gets the exact number of frames of the clip, zero for any length.
        /// A section of that length is chosen in the video, the last frame is repeated if the video is shorter.
        /// </summary>
        public int FrameCount { get; init; }

        /// <summary>
        /// Gets a value indicating whether the audio of the video is kept in the clip.
        /// </summary>
        public bool IsAudioEnabled { get; init; } = true;
    }
}
