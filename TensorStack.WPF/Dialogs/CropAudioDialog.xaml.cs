// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using TensorStack.Common.Common;
using TensorStack.Media.Audio;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Dialogs
{
    /// <summary>
    /// Interaction logic for CropAudioDialog.xaml
    /// </summary>
    public partial class CropAudioDialog : DialogControl
    {
        private const double PreviewAreaWidth = 640;
        private const double PreviewAreaHeight = 220;
        private const double WaveformAreaWidth = 600;
        private const double MinClipSeconds = 0.1;
        private const double SilenceTolerance = 0.005;
        private const int LevelsPerSecond = 100;
        private const int ClipLevelCount = 120;
        private const int TimelineLevelCount = 300;
        private const string TimeFormat = "mm\\:ss\\.ff";
        private static readonly TimeSpan AudioStartTimeout = TimeSpan.FromMilliseconds(500);

        private readonly ClipAudioPlayer _audioPlayer;
        private CropAudioState _state;
        private AudioInputStream _audioStream;
        private AudioInput _audioInput;
        private CancellationTokenSource _loadCancellation;
        private CancellationTokenSource _saveCancellation;
        private AudioInputStream _resultStream;
        private AudioInput _resultAudio;
        private AudioClip _resultClip;
        private AudioRange _resultRange;
        private IReadOnlyList<float> _timelineLevels;
        private IReadOnlyList<float> _clipLevels;
        private TimeSpan _clipLength;
        private float[] _levels;
        private string _resultFile;
        private string _message;
        private string _statusMessage;
        private double _sourceSeconds;
        private double _clipSeconds;
        private double _clipPosition;
        private double _startSeconds;
        private double _endSeconds;
        private double _maxSeconds;
        private double _audioSeconds;
        private long _playTimestamp;
        private long _audioTimestamp;
        private int _sourceSampleRate;
        private int _sourceChannels;
        private int _clipSampleRate;
        private int _clipChannels;
        private bool _isAudioStarting;
        private bool _isFixedLength;
        private bool _isRangeOnly;
        private bool _isPlaying;
        private bool _isClosed;

        /// <summary>
        /// Initializes a new instance of the <see cref="CropAudioDialog"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public CropAudioDialog(IUIConfiguration configuration)
        {
            Settings = configuration;
            _audioPlayer = new ClipAudioPlayer(configuration);
            SaveCommand = new AsyncRelayCommand(SaveAsync, CanExecuteSave);
            CancelCommand = new AsyncRelayCommand(CancelAsync, CanExecuteCancel);
            PlayCommand = new AsyncRelayCommand(PlayAsync, CanPlay);
            InputBindings.Add(new KeyBinding(PlayCommand, Key.Space, ModifierKeys.None));
            InitializeComponent();
        }

        public IUIConfiguration Settings { get; }
        public AsyncRelayCommand SaveCommand { get; }
        public AsyncRelayCommand CancelCommand { get; }
        public AsyncRelayCommand PlayCommand { get; }

        public bool IsLoading => _state == CropAudioState.Loading;
        public bool IsReady => _state == CropAudioState.Ready;
        public bool IsProcessing => _state == CropAudioState.Processing;
        public bool IsFailed => _state == CropAudioState.Failed;
        public bool IsBusy => IsLoading || IsProcessing;
        public bool IsPlaceholderVisible => _clipLevels == null || IsFailed;
        public bool IsWaveformVisible => _clipLevels != null && !IsFailed;
        public bool IsFixedLength => _isFixedLength;
        public bool IsRangeOnly => _isRangeOnly;
        public double PreviewWidth => PreviewAreaWidth;
        public double PreviewHeight => PreviewAreaHeight;
        public double WaveformWidth => WaveformAreaWidth;
        public double SourceSeconds => _sourceSeconds;
        public double ClipSeconds => _clipSeconds;
        public double MinimumSelection => MinClipSeconds;
        public double MaximumSelection => _maxSeconds;
        public double SourcePosition => _startSeconds + _clipPosition;
        public double PlayheadOffset => _clipSeconds > 0 ? _clipPosition / _clipSeconds * WaveformAreaWidth : 0;
        public string SourceText => GetFormatText(_sourceSampleRate, _sourceChannels);
        public string SourceLengthText => GetTimeText(_sourceSeconds);
        public string ClipTitle => _isRangeOnly ? Default.Selection : Default.Clip;
        public string ClipText => _isRangeOnly ? $"{GetTimeText(_startSeconds)} - {GetTimeText(_endSeconds)}" : GetFormatText(_clipSampleRate, _clipChannels);
        public string ClipLengthText => GetTimeText(_clipSeconds);
        public string SelectionStartText => GetTimeText(_startSeconds);
        public string SelectionEndText => GetTimeText(_endSeconds);
        public string PositionText => $"{GetTimeText(_clipPosition)} / {GetTimeText(_clipSeconds)}";

        /// <summary>
        /// Gets the start of the section of the audio that is selected, in seconds.
        /// </summary>
        public double SelectionStart => _startSeconds;

        /// <summary>
        /// Gets the end of the section of the audio that is selected, in seconds.
        /// </summary>
        public double SelectionEnd => _endSeconds;

        /// <summary>
        /// Gets the section of the audio that was chosen, its start and end in seconds, null if the dialog was cancelled.
        /// When only the section is chosen this is the result of the dialog, the audio is not processed.
        /// </summary>
        public AudioRange ResultRange => _resultRange;

        /// <summary>
        /// Gets the clip that was chosen: the section, sample rate and channels, null if the dialog was cancelled.
        /// </summary>
        public AudioClip ResultClip => _resultClip;

        /// <summary>
        /// Gets the file the clip was saved to in the temporary directory, null if the dialog was cancelled or only the section was chosen.
        /// </summary>
        public string ResultFile => _resultFile;

        public CropAudioState State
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
                NotifyPropertyChanged(nameof(IsWaveformVisible));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>
        /// Gets the levels of the whole of the audio, the section is chosen over them.
        /// </summary>
        public IReadOnlyList<float> TimelineLevels
        {
            get { return _timelineLevels; }
            private set { SetProperty(ref _timelineLevels, value); }
        }

        /// <summary>
        /// Gets the levels of the clip, silent where it runs past the end of the audio.
        /// </summary>
        public IReadOnlyList<float> ClipLevels
        {
            get { return _clipLevels; }
            private set
            {
                SetProperty(ref _clipLevels, value);
                NotifyPropertyChanged(nameof(IsPlaceholderVisible));
                NotifyPropertyChanged(nameof(IsWaveformVisible));
            }
        }

        /// <summary>
        /// Gets or sets the time in the clip that is played from, in seconds.
        /// </summary>
        public double ClipPosition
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
        /// Shows the dialog to make a clip of an audio file: a section of it, at the sample rate, channels and length of the options.
        /// With <see cref="CropAudioOptions.IsRangeOnly"/> the section is only chosen: no clip is created and the section is read from <see cref="ResultRange"/>.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The options, the clip the audio is cropped to, null for the defaults.</param>
        /// <returns><c>true</c> if a clip was created, it is read with <see cref="GetAudioStreamResult"/>, or a section was chosen.</returns>
        public Task<bool> ShowDialogAsync(AudioInputStream audio, CropAudioOptions options = default)
        {
            ArgumentNullException.ThrowIfNull(audio);
            _audioStream = audio;
            Initialize(audio.SampleRate, audio.Channels, audio.Duration, options);
            return ShowDialogAsync();
        }


        /// <summary>
        /// Shows the dialog to make a clip of audio (in-memory): a section of it, at the sample rate, channels and length of the options.
        /// With <see cref="CropAudioOptions.IsRangeOnly"/> the section is only chosen: no clip is created and the section is read from <see cref="ResultRange"/>.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The options, the clip the audio is cropped to, null for the defaults.</param>
        /// <returns><c>true</c> if a clip was created, it is read with <see cref="GetAudioResult"/>, or a section was chosen.</returns>
        public Task<bool> ShowDialogAsync(AudioInput audio, CropAudioOptions options = default)
        {
            ArgumentNullException.ThrowIfNull(audio);
            _audioInput = audio;
            Initialize(audio.SampleRate, audio.Channels, audio.Duration, options);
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
        /// Gets the clip as an audio file in the temporary directory, null if the dialog was cancelled or only the section was chosen.
        /// </summary>
        public AudioInputStream GetAudioStreamResult()
        {
            return _resultStream;
        }


        /// <summary>
        /// Gets the clip as audio (in-memory), null if the dialog was cancelled, the audio was a file or only the section was chosen.
        /// The source file of the clip is the file it was saved to in the temporary directory.
        /// </summary>
        public AudioInput GetAudioResult()
        {
            return _resultAudio;
        }


        /// <summary>
        /// Sets the audio and the clip it is cropped to, before the dialog is shown.
        /// </summary>
        /// <param name="sampleRate">The sample rate of the audio.</param>
        /// <param name="channels">The channels of the audio.</param>
        /// <param name="duration">The length of the audio.</param>
        /// <param name="options">The options, null for the defaults.</param>
        private void Initialize(int sampleRate, int channels, TimeSpan duration, CropAudioOptions options)
        {
            var cropOptions = options ?? new CropAudioOptions();
            _sourceSampleRate = sampleRate;
            _sourceChannels = channels;
            _sourceSeconds = duration.TotalSeconds;
            _isRangeOnly = cropOptions.IsRangeOnly;
            _state = CropAudioState.Loading;
            _message = Default.LoadingAudio;
            if (_isRangeOnly)
                Title = Default.SelectAudioRange;

            if (sampleRate <= 0 || channels <= 0 || !(_sourceSeconds > 0))
            {
                // Nothing to crop, the dialog shows why
                _sourceSeconds = 0;
                _state = CropAudioState.Failed;
                _message = Errors.AudioLoadFailed;
                NotifyPropertyChanged(string.Empty);
                return;
            }

            // Clip, the audio is left as it is when only the section is chosen
            _clipSampleRate = !_isRangeOnly && cropOptions.SampleRate > 0 ? cropOptions.SampleRate : sampleRate;
            _clipChannels = !_isRangeOnly && cropOptions.Channels > 0 ? cropOptions.Channels : channels;

            // Length, a clip longer than the audio is filled with silence but a section is never longer than the audio
            _isFixedLength = cropOptions.Duration > TimeSpan.Zero;
            _clipLength = _isFixedLength ? cropOptions.Duration : TimeSpan.Zero;
            _clipSeconds = _isRangeOnly ? Math.Min(_clipLength.TotalSeconds, _sourceSeconds) : _clipLength.TotalSeconds;
            _maxSeconds = !_isFixedLength && cropOptions.MaxDuration > TimeSpan.Zero ? Math.Max(MinClipSeconds, cropOptions.MaxDuration.TotalSeconds) : 0;

            // Section, the one that was chosen before, or the start of the audio for a clip of an exact length and as much of the audio as a clip of any length can be
            if (cropOptions.Range != null && cropOptions.Range.End > cropOptions.Range.Start)
                SetSelection(cropOptions.Range.Start, cropOptions.Range.End);
            else
                SetSelection(0, _sourceSeconds);

            // The bindings were read when the dialog was created, before the audio was known
            NotifyPropertyChanged(string.Empty);
        }


        /// <summary>
        /// Opens the audio once the dialog is loaded.
        /// </summary>
        protected override async void OnLoaded()
        {
            base.OnLoaded();
            await StartAsync();
        }


        /// <summary>
        /// Reads the levels of the audio so it is drawn, and opens it so the clip is heard.
        /// </summary>
        private async Task StartAsync()
        {
            if (IsFailed || (_audioStream == null && _audioInput == null))
                return;

            var cancellation = new CancellationTokenSource();
            var stopToken = cancellation.Token;
            _loadCancellation = cancellation;
            try
            {
                // Audio, the clip can be played once it is open
                _ = StartAudioPlayerAsync(stopToken);

                // Levels, a file is read as it is decoded
                var levels = _audioStream != null
                    ? await _audioStream.GetLevelsAsync(LevelsPerSecond, stopToken)
                    : await Task.Run(() => _audioInput.GetLevels(LevelsPerSecond), stopToken);
                if (_isClosed)
                    return;

                _levels = levels;
                TimelineLevels = GetLevels(levels, 0, _sourceSeconds, TimelineLevelCount);
                UpdateClipLevels();
                Message = null;
                State = CropAudioState.Ready;
                UpdateStatus();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (_isClosed)
                    return;

                Debug.WriteLine($"[CropAudioDialog] Failed to open audio: {ex.Message}");
                ShowFailure(Errors.AudioLoadFailed);
            }
        }


        /// <summary>
        /// Opens the audio so the clip is heard, at the sample rate and channels of the clip so it is heard as the clip will be.
        /// The clip can't be played until the audio is open, or if it can't be opened.
        /// </summary>
        /// <param name="stopToken">The token that stops the audio.</param>
        private async Task StartAudioPlayerAsync(CancellationToken stopToken)
        {
            var isOpen = _audioStream != null
                ? await _audioPlayer.OpenAsync(_audioStream.SourceFile, _clipSampleRate, _clipChannels, stopToken)
                : await _audioPlayer.OpenAsync(_audioInput, _clipSampleRate, _clipChannels, stopToken);
            if (isOpen && !_isClosed)
                CommandManager.InvalidateRequerySuggested();
        }


        /// <summary>
        /// Shows a failure in place of the audio.
        /// </summary>
        /// <param name="message">The message.</param>
        private void ShowFailure(string message)
        {
            StopPlayback();
            StatusMessage = null;
            Message = message;
            State = CropAudioState.Failed;
        }


        /// <summary>
        /// Shows a notice when the clip is longer than the audio, it is filled with silence.
        /// </summary>
        private void UpdateStatus()
        {
            if (!IsReady)
                return;

            StatusMessage = _isFixedLength && !_isRangeOnly && _clipSeconds - _sourceSeconds > SilenceTolerance
                ? Default.AudioShorterThanClip
                : null;
        }


        /// <summary>
        /// Draws the audio of the clip.
        /// </summary>
        private void UpdateClipLevels()
        {
            if (_levels != null)
                ClipLevels = GetLevels(_levels, _startSeconds, _startSeconds + _clipSeconds, ClipLevelCount);
        }


        /// <summary>
        /// Gets the clip for the section that is selected.
        /// </summary>
        private AudioClip GetClip()
        {
            var clip = new AudioClip
            {
                Start = GetTime(_startSeconds),
                Duration = GetTime(_endSeconds - _startSeconds),
                SampleRate = _clipSampleRate,
                Channels = _clipChannels
            };
            if (_isRangeOnly)
                return clip;

            // A clip of any length that ends where the audio does is the audio to its end, however long it is found to be when it is read
            if (_isFixedLength)
                return clip with { Duration = _clipLength };

            return _endSeconds >= _sourceSeconds ? clip with { Duration = TimeSpan.Zero } : clip;
        }


        /// <summary>
        /// Gets the section that is selected, in seconds of the audio to the nearest thousandth.
        /// A section that ends where the audio does ends at the exact length of the audio.
        /// </summary>
        private AudioRange GetRange()
        {
            var end = _endSeconds >= _sourceSeconds ? _sourceSeconds : Math.Round(_endSeconds, 3);
            return new AudioRange(Math.Min(Math.Round(_startSeconds, 3), end), end);
        }


        /// <summary>
        /// Sets the section of the audio the clip is made from.
        /// A clip of an exact length is moved, a clip of any length takes its length from the section.
        /// </summary>
        /// <param name="startSeconds">The start of the section.</param>
        /// <param name="endSeconds">The end of the section.</param>
        private void SetSelection(double startSeconds, double endSeconds)
        {
            if (_isFixedLength)
            {
                // The section ends where the clip does, audio shorter than the clip is all of it
                _startSeconds = Math.Clamp(startSeconds, 0, Math.Max(0, _sourceSeconds - _clipSeconds));
                _endSeconds = Math.Min(_sourceSeconds, _startSeconds + _clipSeconds);
            }
            else
            {
                var minSeconds = Math.Min(MinClipSeconds, _sourceSeconds);
                _startSeconds = Math.Clamp(startSeconds, 0, Math.Max(0, _sourceSeconds - minSeconds));
                _endSeconds = Math.Min(_sourceSeconds, Math.Max(endSeconds, _startSeconds + minSeconds));
                if (_maxSeconds > 0)
                    _endSeconds = Math.Min(_endSeconds, _startSeconds + _maxSeconds);

                _clipSeconds = _endSeconds - _startSeconds;
            }

            NotifyPropertyChanged(nameof(SelectionStart));
            NotifyPropertyChanged(nameof(SelectionEnd));
            NotifyPropertyChanged(nameof(SelectionStartText));
            NotifyPropertyChanged(nameof(SelectionEndText));
            NotifyPropertyChanged(nameof(ClipSeconds));
            NotifyPropertyChanged(nameof(ClipText));
            NotifyPropertyChanged(nameof(ClipLengthText));
            UpdateClipLevels();
            UpdateStatus();

            // Position, the clip is played from its start
            SetClipPosition(0);
            if (_isPlaying)
                StartClock(_clipPosition);
        }


        /// <summary>
        /// Sets the time in the clip that is played from.
        /// </summary>
        /// <param name="clipSeconds">The time in the clip, in seconds.</param>
        private void SetClipPosition(double clipSeconds)
        {
            _clipPosition = Math.Clamp(clipSeconds, 0, Math.Max(0, _clipSeconds));
            NotifyPropertyChanged(nameof(ClipPosition));
            NotifyPropertyChanged(nameof(SourcePosition));
            NotifyPropertyChanged(nameof(PlayheadOffset));
            NotifyPropertyChanged(nameof(PositionText));
        }


        /// <summary>
        /// Moves the position to an offset in the audio of the clip.
        /// </summary>
        /// <param name="x">The offset.</param>
        private void Seek(double x)
        {
            if (IsReady)
                ClipPosition = Math.Clamp(x / WaveformAreaWidth, 0, 1) * _clipSeconds;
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
            if (_clipPosition >= _clipSeconds)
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
            return IsReady && _audioPlayer.IsOpen;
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
        /// Starts the clock the clip is played by at a time in the clip, the audio is played from the same time.
        /// </summary>
        /// <param name="clipSeconds">The time in the clip, in seconds.</param>
        private void StartClock(double clipSeconds)
        {
            _playTimestamp = Stopwatch.GetTimestamp() - (long)(clipSeconds * Stopwatch.Frequency);
            _isAudioStarting = false;
            if (!_audioPlayer.IsOpen)
                return;

            // No audio to play, the clip is silent after the audio ends
            var audioSeconds = _startSeconds + clipSeconds;
            if (audioSeconds >= _audioPlayer.Duration.TotalSeconds)
            {
                _audioPlayer.Pause();
                return;
            }

            // Audio, the clock waits for it to start so the position is where the audio is heard
            _audioPlayer.Play(TimeSpan.FromSeconds(audioSeconds));
            _audioSeconds = audioSeconds;
            _audioTimestamp = Stopwatch.GetTimestamp();
            _isAudioStarting = true;
        }


        /// <summary>
        /// Starts the clock from the time of the audio once the audio is heard, the audio takes a moment to start after it is moved.
        /// </summary>
        /// <returns><c>true</c> if the clock is running, <c>false</c> while it waits for the audio.</returns>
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
            var clipSeconds = isAudioStarted ? audioSeconds - _startSeconds : _clipPosition;
            _playTimestamp = Stopwatch.GetTimestamp() - (long)(clipSeconds * Stopwatch.Frequency);
            return true;
        }


        /// <summary>
        /// Shows the time the clip has played to, the clip is played again when it ends.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void OnRendering(object sender, EventArgs e)
        {
            if (!_isPlaying || !StartAudioClock())
                return;

            var clipSeconds = Stopwatch.GetElapsedTime(_playTimestamp).TotalSeconds;
            if (clipSeconds >= _clipSeconds)
            {
                clipSeconds = 0;
                StartClock(0);
            }
            SetClipPosition(clipSeconds);
        }


        /// <summary>
        /// Stops the audio being read and played.
        /// </summary>
        private void StopAudio()
        {
            _isClosed = true;
            StopPlayback();
            _isAudioStarting = false;
            _audioPlayer.Close();
            try
            {
                _saveCancellation?.Cancel();
            }
            catch (ObjectDisposedException) { }

            var cancellation = _loadCancellation;
            _loadCancellation = null;
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }
        }


        /// <summary>
        /// Creates the clip and closes the dialog, when only the section is chosen the audio is not processed.
        /// </summary>
        protected override async Task SaveAsync()
        {
            if (!IsReady)
                return;

            var clip = GetClip();
            var range = GetRange();
            if (_isRangeOnly)
            {
                // Section, read from the dialog once it is closed
                StopPlayback();
                _resultClip = clip;
                _resultRange = range;
                await base.SaveAsync();
                return;
            }

            var clipFile = FileHelper.RandomFileName(Settings.DirectoryTemp, "wav");
            try
            {
                StopPlayback();
                Message = Default.CreatingClip;
                State = CropAudioState.Processing;
                using (var cancellation = new CancellationTokenSource())
                {
                    _saveCancellation = cancellation;
                    if (_audioStream != null)
                    {
                        // File
                        _resultStream = await _audioStream.CreateClipAsync(clipFile, clip, cancellation.Token);
                    }
                    else
                    {
                        // Audio (in-memory), the clip is saved so it has a file like audio that is loaded
                        var audioInput = new AudioInput(await Task.Run(() => _audioInput.GetClip(clip), cancellation.Token));
                        await audioInput.SaveAsync(clipFile, cancellation.Token);
                        _resultStream = await AudioInputStream.CreateAsync(clipFile);
                        _resultAudio = audioInput;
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
                _resultRange = range;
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

                Debug.WriteLine($"[CropAudioDialog] Failed to create clip: {ex.Message}");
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
        /// Shows the audio again after the clip could not be created.
        /// </summary>
        private void ShowReady()
        {
            Message = null;
            State = CropAudioState.Ready;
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
            _resultAudio = null;
            _resultClip = null;
            _resultRange = null;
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

            StopAudio();
            await base.CancelAsync();
        }


        /// <summary>
        /// Closes the dialog, a clip that is being created is stopped.
        /// </summary>
        protected override async Task CloseAsync()
        {
            StopAudio();
            await base.CloseAsync();
        }


        /// <summary>
        /// Stops the audio when the dialog is closed, however it was closed.
        /// </summary>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected override void OnClosed(EventArgs e)
        {
            StopAudio();
            if (DialogResult != true && _resultFile != null)
                ClearResult(_resultFile);

            base.OnClosed(e);
        }


        /// <summary>
        /// Handles the RangeChanged event of the TimelineControl control, the section of the audio is changed.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void TimelineControl_RangeChanged(object sender, EventArgs e)
        {
            SetSelection(TimelineControl.RangeStart, TimelineControl.RangeEnd);
        }


        /// <summary>
        /// Handles the MouseLeftButtonDown event of the WaveformControl control, the position is moved to the mouse.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void WaveformControl_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            WaveformControl.CaptureMouse();
            Seek(e.GetPosition(WaveformControl).X);
        }


        /// <summary>
        /// Handles the MouseMove event of the WaveformControl control, the position follows the mouse while its button is down.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        private void WaveformControl_MouseMove(object sender, MouseEventArgs e)
        {
            if (WaveformControl.IsMouseCaptured)
                Seek(e.GetPosition(WaveformControl).X);
        }


        /// <summary>
        /// Handles the MouseLeftButtonUp event of the WaveformControl control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void WaveformControl_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            WaveformControl.ReleaseMouseCapture();
        }


        /// <summary>
        /// Gets the levels a part of the audio is drawn with, the square root lifts quiet audio that is too small to see on a linear scale.
        /// </summary>
        /// <param name="levels">The levels of the whole of the audio.</param>
        /// <param name="startSeconds">The start of the part.</param>
        /// <param name="endSeconds">The end of the part, the audio is silent after it ends.</param>
        /// <param name="count">The number of levels.</param>
        private static float[] GetLevels(float[] levels, double startSeconds, double endSeconds, int count)
        {
            var result = new float[count];
            var firstLevel = startSeconds * LevelsPerSecond;
            var levelsPerResult = (endSeconds - startSeconds) * LevelsPerSecond / count;
            for (int i = 0; i < result.Length; i++)
            {
                // The peak of the audio the level stands for, none of the audio before or after the part
                var start = (int)Math.Round(firstLevel + i * levelsPerResult, MidpointRounding.AwayFromZero);
                var end = Math.Max(start + 1, (int)Math.Round(firstLevel + (i + 1) * levelsPerResult, MidpointRounding.AwayFromZero));
                var peakLevel = 0f;
                for (int n = Math.Max(0, start); n < Math.Min(levels.Length, end); n++)
                {
                    peakLevel = Math.Max(peakLevel, levels[n]);
                }
                result[i] = MathF.Sqrt(Math.Clamp(peakLevel, 0f, 1f));
            }
            return result;
        }


        /// <summary>
        /// Formats the sample rate and channels of audio.
        /// </summary>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        private static string GetFormatText(int sampleRate, int channels)
        {
            return $"{sampleRate} hz, {channels} {Default.Channels}";
        }


        /// <summary>
        /// Gets a time in the audio to the nearest tick, so a time is not cut short by the last digits of its seconds.
        /// </summary>
        /// <param name="seconds">The time, in seconds.</param>
        private static TimeSpan GetTime(double seconds)
        {
            return TimeSpan.FromTicks((long)Math.Round(Math.Max(0, seconds) * TimeSpan.TicksPerSecond));
        }


        /// <summary>
        /// Formats a time in the audio, to the nearest hundredth of a second.
        /// </summary>
        /// <param name="seconds">The time, in seconds.</param>
        private static string GetTimeText(double seconds)
        {
            var time = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, seconds) * 100) * 10);
            return time.ToString(time.TotalHours >= 1 ? "h\\:" + TimeFormat : TimeFormat);
        }
    }


    public enum CropAudioState
    {
        Loading = 0,
        Ready = 1,
        Processing = 2,
        Failed = 3
    }


    /// <summary>
    /// The options of an audio crop: the clip the audio is cropped to, for the model that receives it.
    /// </summary>
    public sealed record CropAudioOptions
    {
        /// <summary>
        /// Gets the sample rate of the clip, zero for the sample rate of the audio.
        /// </summary>
        public int SampleRate { get; init; }

        /// <summary>
        /// Gets the channels of the clip, zero for the channels of the audio.
        /// </summary>
        public int Channels { get; init; }

        /// <summary>
        /// Gets the exact length of the clip, zero for any length.
        /// A section of that length is chosen in the audio, the clip is filled with silence if the audio is shorter.
        /// </summary>
        public TimeSpan Duration { get; init; }

        /// <summary>
        /// Gets the longest a clip of any length can be, zero for no limit.
        /// </summary>
        public TimeSpan MaxDuration { get; init; }

        /// <summary>
        /// Gets the section that is selected when the dialog opens, null for the start of the audio.
        /// The section a dialog returned can be passed to choose it again.
        /// </summary>
        public AudioRange Range { get; init; }

        /// <summary>
        /// Gets a value indicating whether only the section is chosen, for a model that works on a part of its input.
        /// The audio is not processed and no clip is created, the section is read from <see cref="CropAudioDialog.ResultRange"/> once the dialog closes.
        /// The sample rate and channels are not used, the length and the longest length still limit the section.
        /// </summary>
        public bool IsRangeOnly { get; init; }
    }


    /// <summary>
    /// A section of audio.
    /// </summary>
    /// <param name="Start">The start of the section, in seconds of the audio.</param>
    /// <param name="End">The end of the section, in seconds of the audio.</param>
    public sealed record AudioRange(double Start, double End)
    {
        public double Duration => End - Start;
    }
}
