// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Media.Audio;

namespace TensorStack.WPF.Dialogs
{
    /// <summary>
    /// Plays the audio of a clip while it is previewed in a crop dialog.
    /// The audio is copied to a WAV file of its own in the temporary directory: a player moves in it at once and to the exact time,
    /// in a video or a compressed file it takes long enough that a clip would wait for its sound every time it starts again.
    /// </summary>
    internal sealed class ClipAudioPlayer
    {
        private static readonly TimeSpan MaxFileDuration = TimeSpan.FromMinutes(30);
        private readonly IUIConfiguration _configuration;
        private MediaPlayer _mediaPlayer;
        private TimeSpan _duration;
        private string _audioFile;
        private bool _isClosed;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClipAudioPlayer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration, the audio is played at the input volume.</param>
        public ClipAudioPlayer(IUIConfiguration configuration)
        {
            _configuration = configuration;
        }

        public bool IsOpen => _mediaPlayer != null;
        public TimeSpan Duration => _duration;
        public TimeSpan Position => _mediaPlayer?.Position ?? TimeSpan.Zero;


        /// <summary>
        /// Opens the audio of an audio or video file, nothing is played until it is asked for.
        /// </summary>
        /// <param name="sourceFile">The audio or video file.</param>
        /// <param name="sampleRate">The sample rate the audio is played at, zero for the sample rate of the file.</param>
        /// <param name="channels">The channels the audio is played with, zero for the channels of the file.</param>
        /// <param name="stopToken">The token that stops the audio being opened.</param>
        /// <returns><c>true</c> if the audio can be played.</returns>
        public async Task<bool> OpenAsync(string sourceFile, int sampleRate = 0, int channels = 0, CancellationToken stopToken = default)
        {
            var audioFile = default(string);
            try
            {
                // Copy, the audio of a long file is played from the file itself
                var audioStream = await AudioInputStream.CreateAsync(sourceFile);
                if (audioStream.Duration <= MaxFileDuration)
                    audioFile = await CopyAudioAsync(audioStream, sampleRate, channels, stopToken);

                return Open(audioFile ?? sourceFile, audioFile, audioStream.Duration);
            }
            catch (Exception ex)
            {
                return OnOpenFailed(ex, audioFile);
            }
        }


        /// <summary>
        /// Opens audio (in-memory), nothing is played until it is asked for.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="sampleRate">The sample rate the audio is played at, zero for the sample rate of the audio.</param>
        /// <param name="channels">The channels the audio is played with, zero for the channels of the audio.</param>
        /// <param name="stopToken">The token that stops the audio being opened.</param>
        /// <returns><c>true</c> if the audio can be played.</returns>
        public async Task<bool> OpenAsync(AudioTensor audioTensor, int sampleRate = 0, int channels = 0, CancellationToken stopToken = default)
        {
            var audioFile = FileHelper.RandomFileName(_configuration.DirectoryTemp, "wav");
            try
            {
                // Converted the way a clip of the audio is, so it is heard as the clip will be
                var audioClip = new AudioClip { SampleRate = Math.Max(0, sampleRate), Channels = Math.Max(0, channels) };
                var audio = await Task.Run(() => audioTensor.GetClip(audioClip), stopToken);
                await audio.SaveAsync(audioFile, stopToken);
                return Open(audioFile, audioFile, audio.Duration);
            }
            catch (Exception ex)
            {
                return OnOpenFailed(ex, audioFile);
            }
        }


        /// <summary>
        /// Plays the audio from a time, at the input volume.
        /// </summary>
        /// <param name="position">The time in the audio.</param>
        public void Play(TimeSpan position)
        {
            if (_mediaPlayer == null)
                return;

            _mediaPlayer.Volume = _configuration.VolumeInput;
            _mediaPlayer.IsMuted = _configuration.IsVolumeInputMute;
            _mediaPlayer.Position = position;
            _mediaPlayer.Play();
        }


        /// <summary>
        /// Pauses the audio.
        /// </summary>
        public void Pause()
        {
            _mediaPlayer?.Pause();
        }


        /// <summary>
        /// Closes the audio so its file is released, the copy of the audio is deleted.
        /// </summary>
        public void Close()
        {
            _isClosed = true;
            CloseMedia();
        }


        /// <summary>
        /// Opens the player on an audio file.
        /// </summary>
        /// <param name="playerFile">The file that is played.</param>
        /// <param name="audioFile">The copy of the audio that is deleted with the player, null when the file itself is played.</param>
        /// <param name="duration">The length of the audio.</param>
        /// <returns><c>true</c> if the audio can be played, <c>false</c> if the player was closed while the audio was copied.</returns>
        private bool Open(string playerFile, string audioFile, TimeSpan duration)
        {
            if (_isClosed)
            {
                FileHelper.QueueDeleteFile(audioFile);
                return false;
            }

            CloseMedia();
            _audioFile = audioFile;
            _duration = duration;
            _mediaPlayer = new MediaPlayer { ScrubbingEnabled = false };
            _mediaPlayer.MediaFailed += MediaPlayer_MediaFailed;
            _mediaPlayer.Open(new Uri(Path.GetFullPath(playerFile)));
            _mediaPlayer.Pause();
            return true;
        }


        /// <summary>
        /// Copies the audio to a WAV file in the temporary directory.
        /// </summary>
        /// <param name="audioStream">The audio stream.</param>
        /// <param name="sampleRate">The sample rate of the copy, zero for the sample rate of the audio.</param>
        /// <param name="channels">The channels of the copy, zero for the channels of the audio.</param>
        /// <param name="stopToken">The token that stops the copy.</param>
        /// <returns>The copy, null if the audio could not be copied, it is then played from its own file.</returns>
        private async Task<string> CopyAudioAsync(AudioInputStream audioStream, int sampleRate, int channels, CancellationToken stopToken)
        {
            var audioFile = FileHelper.RandomFileName(_configuration.DirectoryTemp, "wav");
            try
            {
                await audioStream.SaveAsync(audioFile, sampleRate > 0 ? sampleRate : default(float?), channels > 0 ? channels : default(int?), stopToken);
                return audioFile;
            }
            catch (OperationCanceledException)
            {
                FileHelper.QueueDeleteFile(audioFile);
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ClipAudioPlayer] Failed to copy audio: {ex.Message}");
                FileHelper.QueueDeleteFile(audioFile);
                return null;
            }
        }


        /// <summary>
        /// Called when the audio can't be opened, the clip is played without sound.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="audioFile">The copy of the audio.</param>
        private bool OnOpenFailed(Exception exception, string audioFile)
        {
            if (exception is not OperationCanceledException)
                Debug.WriteLine($"[ClipAudioPlayer] Audio failed: {exception.Message}");

            CloseMedia();
            FileHelper.QueueDeleteFile(audioFile);
            return false;
        }


        /// <summary>
        /// Closes the player and deletes the copy of the audio.
        /// </summary>
        private void CloseMedia()
        {
            var mediaPlayer = _mediaPlayer;
            var audioFile = _audioFile;
            _mediaPlayer = null;
            _audioFile = null;
            if (mediaPlayer != null)
            {
                mediaPlayer.MediaFailed -= MediaPlayer_MediaFailed;
                mediaPlayer.Stop();
                mediaPlayer.Close();
            }
            FileHelper.QueueDeleteFile(audioFile);
        }


        /// <summary>
        /// Handles the MediaFailed event of the player, the clip is played without sound.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="ExceptionEventArgs"/> instance containing the event data.</param>
        private void MediaPlayer_MediaFailed(object sender, ExceptionEventArgs e)
        {
            Debug.WriteLine($"[ClipAudioPlayer] Audio failed: {e.ErrorException?.Message}");
            CloseMedia();
        }
    }
}
