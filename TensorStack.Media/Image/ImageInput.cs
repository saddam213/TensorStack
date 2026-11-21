// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Image;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Image
{
    /// <summary>
    /// ImageInput implementation with SkiaSharp.SKBitmap.
    /// </summary>
    public class ImageInput : ImageInputBase
    {
        private readonly string _sourceFile;
        private SKBitmap _image;
        private bool _ownsImage;

        /// <summary>
        /// Initializes a new instance of the <see cref="ImageInput"/> class.
        /// </summary>
        /// <param name="tensor">The tensor.</param>
        public ImageInput(ImageTensor tensor) : base(tensor)
        {
            _image = tensor.ToBitmap();
            _ownsImage = true;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ImageInput"/> class, the caller keeps ownership of the image.
        /// </summary>
        /// <param name="image">The image.</param>
        public ImageInput(SKBitmap image)
            : base(image.ToTensor())
        {
            _image = image;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="ImageInput"/> class.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <exception cref="System.Exception">Failed to decode image</exception>
        public ImageInput(string filename)
            : this(SKBitmap.Decode(filename) ?? throw new Exception($"Failed to decode image '{filename}'."))
        {
            _sourceFile = filename;
            _ownsImage = true;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="ImageInput"/> class.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="resizeMode">The resize mode.</param>
        public ImageInput(string filename, int width, int height, ResizeMode resizeMode = ResizeMode.Stretch) : this(filename)
        {
            Resize(width, height, resizeMode);
        }


        /// <summary>
        /// Gets the image.
        /// </summary>
        public SKBitmap Image => _image;

        /// <summary>
        /// Gets the source filename.
        /// </summary>
        public override string SourceFile => _sourceFile;


        /// <summary>
        /// Saves the image.
        /// </summary>
        /// <param name="filename">The filename.</param>
        public override void Save(string filename)
        {
            using (var image = SKImage.FromBitmap(Image))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
            {
                File.WriteAllBytes(filename, data.ToArray());
            }
        }


        /// <summary>
        /// Save the Image to file
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <returns>Task.</returns>
        public override async Task SaveAsync(string filename, CancellationToken cancellationToken = default)
        {
            using (var image = SKImage.FromBitmap(Image))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
            {
                await File.WriteAllBytesAsync(filename, data.ToArray(), cancellationToken);
            }
        }


        /// <summary>
        /// Called when Tensor data has changed
        /// </summary>
        protected override void OnTensorDataChanged()
        {
            base.OnTensorDataChanged();
            if (_ownsImage)
                _image?.Dispose();

            _image = this.ToBitmap();
            _ownsImage = true;
        }


        /// <summary>
        /// Releases resources, only an owned image is disposed and never from the finalizer.
        /// </summary>
        /// <param name="disposing"><c>true</c> when called from Dispose, <c>false</c> from the finalizer.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && _ownsImage)
                _image?.Dispose();

            _image = null;
            base.Dispose(disposing);
        }

    }
}
