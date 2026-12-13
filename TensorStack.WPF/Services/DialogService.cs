// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using System;
using System.IO;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Media.Audio;
using TensorStack.Media.Video;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Dialogs;
using TensorStack.WPF.Image;

namespace TensorStack.WPF.Services
{
    public sealed class DialogService
    {
        private static DialogFactory _dialogFactory;

        public DialogService(IServiceProvider serviceProvider)
        {
            if (_dialogFactory != null)
                throw new Exception("DialogService already initialized");

            _dialogFactory = new DialogFactory(serviceProvider);
        }

        public static T GetDialog<T>() where T : DialogControl
        {
            return GetDialogInstance<T>();
        }


        public static async Task<bool> ShowErrorAsync(string title, string message)
        {
            var dialog = GetDialogInstance<MessageDialog>();
            var result = await dialog.ShowDialogAsync(title, message, MessageDialogType.Ok, MessageBoxIconType.Error, MessageBoxStyleType.Danger);
            return new DialogResult(result, false);
        }

        public static async Task<DialogResult> ShowMessageAsync(string title, string message, MessageDialogType dialogType = MessageDialogType.Ok, MessageBoxIconType messageBoxIcon = MessageBoxIconType.None, MessageBoxStyleType messageBoxStyle = MessageBoxStyleType.None, bool isDontAskEnabled = false)
        {
            var dialog = GetDialogInstance<MessageDialog>();
            var result = await dialog.ShowDialogAsync(title, message, dialogType, messageBoxIcon, messageBoxStyle, isDontAskEnabled);
            return new DialogResult(result, dialog.IsDontAskSelected);
        }

        public static Task<string> OpenFolderAsync(string title, string initialDirectory = default)
        {
            var folderBrowserDialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = title,
                InitialDirectory = initialDirectory,
                UseDescriptionForTitle = true,
                AutoUpgradeEnabled = true
            };

            var ownerWindow = _dialogFactory.GetOwner<WindowMainBase>();
            var dialogResult = folderBrowserDialog.ShowDialog(ownerWindow);
            if (dialogResult == System.Windows.Forms.DialogResult.OK)
                return Task.FromResult(folderBrowserDialog.SelectedPath);

            return Task.FromResult<string>(default);
        }


        public static Task<string> SaveFileAsync(string title, string initialFilename, string initialDirectory = default, string filter = default, string defualtExt = default)
        {
            var saveFileDialog = new SaveFileDialog
            {
                Title = title,
                Filter = filter,
                DefaultExt = defualtExt,
                AddExtension = true,
                RestoreDirectory = string.IsNullOrEmpty(initialDirectory),
                InitialDirectory = initialDirectory,
                FileName = initialFilename
            };

            var ownerWindow = _dialogFactory.GetOwner<WindowMainBase>();
            var dialogResult = saveFileDialog.ShowDialog(ownerWindow);
            if (dialogResult == true)
                return Task.FromResult(saveFileDialog.FileName);

            return Task.FromResult<string>(default);
        }


        public static Task<string> OpenFileAsync(string title, string initialDirectory = default, string filter = default, string defualtExt = default)
        {
            if (Path.HasExtension(initialDirectory))
                initialDirectory = Path.GetDirectoryName(initialDirectory);

            var openFileDialog = new OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true,
                InitialDirectory = initialDirectory,
                RestoreDirectory = string.IsNullOrEmpty(initialDirectory),
                DefaultExt = defualtExt,
                AddExtension = true,
                Multiselect = false
            };

            var ownerWindow = _dialogFactory.GetOwner<WindowMainBase>();
            var dialogResult = openFileDialog.ShowDialog(ownerWindow);
            if (dialogResult == true)
                return Task.FromResult(openFileDialog.FileName);

            return Task.FromResult<string>(default);
        }


        public static async Task<DialogResult> DownloadAsync(string message, string downloadSource, string downloadDestination)
        {
            var dialog = GetDialogInstance<DownloadDialog>();
            var result = await dialog.ShowDialogAsync(message, downloadSource, downloadDestination);
            return new DialogResult(result, false);
        }


        public static async Task<DialogResult> DownloadAsync(string message, string[] downloadSource, string downloadDestination)
        {
            var dialog = GetDialogInstance<DownloadDialog>();
            var result = await dialog.ShowDialogAsync(message, downloadSource, downloadDestination);
            return new DialogResult(result, false);
        }


        /// <summary>
        /// Shows the capture dialog to take an image with a camera.
        /// </summary>
        /// <param name="options">The capture options (crop size), null for the defaults.</param>
        /// <returns>The image, null if the dialog was cancelled.</returns>
        public static async Task<ImageInput> CaptureImageAsync(CaptureOptions options = default)
        {
            var dialog = GetDialogInstance<CaptureDialog>();
            if (!await dialog.ShowDialogAsync(MediaType.Image, options))
                return null;

            return dialog.GetImageResult();
        }


        /// <summary>
        /// Shows the capture dialog to record audio with a microphone.
        /// </summary>
        /// <param name="options">The capture options (sample rate, channels, length), null for the defaults.</param>
        /// <returns>The audio, its source file is the recording in the temporary directory, null if the dialog was cancelled.</returns>
        public static async Task<AudioInput> CaptureAudioAsync(CaptureOptions options = default)
        {
            var dialog = GetDialogInstance<CaptureDialog>();
            if (!await dialog.ShowDialogAsync(MediaType.Audio, options))
                return null;

            return dialog.GetAudioResult();
        }


        /// <summary>
        /// Shows the capture dialog to record a video with a camera and microphone.
        /// </summary>
        /// <param name="options">The capture options (crop size, frame rate, frame count or length), null for the defaults.</param>
        /// <returns>The VideoSequence (in-memory) with its audio, its source file is the recording in the temporary directory, null if the dialog was cancelled.</returns>
        public static async Task<VideoInput> CaptureVideoAsync(CaptureOptions options = default)
        {
            var dialog = GetDialogInstance<CaptureDialog>();
            if (!await dialog.ShowDialogAsync(MediaType.Video, options))
                return null;

            return await dialog.GetVideoResultAsync();
        }


        /// <summary>
        /// Shows the capture dialog to capture an image, a video or audio as a file.
        /// </summary>
        /// <param name="mediaType">The media to capture: an image, a video or audio.</param>
        /// <param name="options">The capture options, null for the defaults.</param>
        /// <param name="isHistoryEnabled">if set to <c>true</c> the capture is moved to the history folder, so it is kept when the temporary directory is cleared.</param>
        /// <returns>The file (png, mp4 or wav), null if the dialog was cancelled.</returns>
        public static async Task<string> CaptureFileAsync(MediaType mediaType, CaptureOptions options = default, bool isHistoryEnabled = false)
        {
            var dialog = GetDialogInstance<CaptureDialog>();
            if (!await dialog.ShowDialogAsync(mediaType, options))
                return null;

            // An image is only kept as the file
            using (dialog.GetImageResult())
            {
                var filename = await dialog.GetResultFileAsync();
                return isHistoryEnabled ? dialog.MoveResultToHistory() : filename;
            }
        }


        /// <summary>
        /// Shows the crop dialog to crop an image: an area of it, scaled to the size the receiving model needs.
        /// </summary>
        /// <param name="image">The image, null to choose an image file in the dialog.</param>
        /// <param name="options">The crop options (size), null for the defaults.</param>
        /// <returns>The cropped image, its source file is the file of the image it was cropped from, null if the dialog was cancelled.</returns>
        public static async Task<ImageInput> CropImageAsync(ImageInput image, CropImageOptions options = default)
        {
            var dialog = GetDialogInstance<CropImageDialog>();
            if (!await dialog.ShowDialogAsync(image?.Image, options))
                return null;

            return new ImageInput(dialog.GetImageResult(), dialog.ImageFile ?? image?.SourceFile);
        }


        /// <summary>
        /// Shows the crop dialog to make a clip of a video file: a section of it, cropped to the size, frame rate and frame count the receiving model needs.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="options">The crop options (size, frame rate, frame count), null for the defaults.</param>
        /// <param name="isHistoryEnabled">if set to <c>true</c> the clip is moved to the history folder, so it is kept when the temporary directory is cleared.</param>
        /// <returns>The clip, a video file, null if the dialog was cancelled.</returns>
        public static async Task<VideoInputStream> CropVideoAsync(VideoInputStream video, CropVideoOptions options = default, bool isHistoryEnabled = false)
        {
            var dialog = GetDialogInstance<CropVideoDialog>();
            if (!await dialog.ShowDialogAsync(video, options))
                return null;

            if (isHistoryEnabled)
                return await VideoInputStream.CreateAsync(dialog.MoveResultToHistory());

            return dialog.GetVideoStreamResult();
        }


        /// <summary>
        /// Shows the crop dialog to make a clip of a video (in-memory): a section of it, cropped to the size, frame rate and frame count the receiving model needs.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="options">The crop options (size, frame rate, frame count), null for the defaults.</param>
        /// <returns>The clip (in-memory) with its audio, its source file is the clip in the temporary directory, null if the dialog was cancelled.</returns>
        public static async Task<VideoInput> CropVideoAsync(VideoInput video, CropVideoOptions options = default)
        {
            var dialog = GetDialogInstance<CropVideoDialog>();
            if (!await dialog.ShowDialogAsync(video, options))
                return null;

            return dialog.GetVideoResult();
        }


        /// <summary>
        /// Shows the crop dialog to make a clip of an audio file: a section of it, at the sample rate, channels and length the receiving model needs.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The crop options (sample rate, channels, length), null for the defaults.</param>
        /// <param name="isHistoryEnabled">if set to <c>true</c> the clip is moved to the history folder, so it is kept when the temporary directory is cleared.</param>
        /// <returns>The clip, an audio file, null if the dialog was cancelled.</returns>
        public static async Task<AudioInputStream> CropAudioAsync(AudioInputStream audio, CropAudioOptions options = default, bool isHistoryEnabled = false)
        {
            var dialog = GetDialogInstance<CropAudioDialog>();
            if (!await dialog.ShowDialogAsync(audio, GetCropAudioOptions(options, false)))
                return null;

            if (isHistoryEnabled)
                return await AudioInputStream.CreateAsync(dialog.MoveResultToHistory());

            return dialog.GetAudioStreamResult();
        }


        /// <summary>
        /// Shows the crop dialog to make a clip of audio (in-memory): a section of it, at the sample rate, channels and length the receiving model needs.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The crop options (sample rate, channels, length), null for the defaults.</param>
        /// <returns>The clip (in-memory), its source file is the clip in the temporary directory, null if the dialog was cancelled.</returns>
        public static async Task<AudioInput> CropAudioAsync(AudioInput audio, CropAudioOptions options = default)
        {
            var dialog = GetDialogInstance<CropAudioDialog>();
            if (!await dialog.ShowDialogAsync(audio, GetCropAudioOptions(options, false)))
                return null;

            return dialog.GetAudioResult();
        }


        /// <summary>
        /// Shows the crop dialog to choose a section of an audio file, for a model that works on a part of its input.
        /// The audio is not processed, only the start and end of the section are returned.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The crop options (length, longest length, the section that is selected first), null for the defaults.</param>
        /// <returns>The section, its start and end in seconds, null if the dialog was cancelled.</returns>
        public static async Task<AudioRange> SelectAudioRangeAsync(AudioInputStream audio, CropAudioOptions options = default)
        {
            var dialog = GetDialogInstance<CropAudioDialog>();
            if (!await dialog.ShowDialogAsync(audio, GetCropAudioOptions(options, true)))
                return null;

            return dialog.ResultRange;
        }


        /// <summary>
        /// Shows the crop dialog to choose a section of audio (in-memory), for a model that works on a part of its input.
        /// The audio is not processed, only the start and end of the section are returned.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="options">The crop options (length, longest length, the section that is selected first), null for the defaults.</param>
        /// <returns>The section, its start and end in seconds, null if the dialog was cancelled.</returns>
        public static async Task<AudioRange> SelectAudioRangeAsync(AudioInput audio, CropAudioOptions options = default)
        {
            var dialog = GetDialogInstance<CropAudioDialog>();
            if (!await dialog.ShowDialogAsync(audio, GetCropAudioOptions(options, true)))
                return null;

            return dialog.ResultRange;
        }


        /// <summary>
        /// Gets the options of an audio crop that makes a clip, or one that only chooses a section.
        /// </summary>
        /// <param name="options">The crop options, null for the defaults.</param>
        /// <param name="isRangeOnly">if set to <c>true</c> only the section is chosen.</param>
        private static CropAudioOptions GetCropAudioOptions(CropAudioOptions options, bool isRangeOnly)
        {
            return (options ?? new CropAudioOptions()) with { IsRangeOnly = isRangeOnly };
        }


        private static T GetDialogInstance<T>() where T : DialogControl
        {
            return _dialogFactory.CreateDialog<T, WindowMainBase>();
        }
    }


    public sealed class DialogFactory
    {
        private readonly IServiceProvider _serviceProvider;

        public DialogFactory(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public T GetOwner<T>() where T : WindowMainBase
        {
            return _serviceProvider.GetRequiredService<T>();
        }

        public T CreateDialog<T>() where T : DialogControl
        {
            return _serviceProvider.GetRequiredService<T>();
        }

        public T CreateDialog<T, U>() where T : DialogControl where U : WindowMainBase
        {
            var dialog = CreateDialog<T>();
            dialog.Owner = GetOwner<U>();
            return dialog;
        }
    }
}
