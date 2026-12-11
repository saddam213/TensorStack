using OpenCvSharp;
using System;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.VisionCpp.Common;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// An image to single channel map model running on ncnn, vision.cpp or OpenCV.
    /// </summary>
    internal sealed unsafe class MapModel : IDisposable
    {
        private readonly ExtractorConfig _config;
        private NcnnNet _ncnnNet;
        private VisionCppContext _visionCppModel;

        /// <summary>
        /// Initializes a new instance of the <see cref="MapModel"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public MapModel(ExtractorConfig config)
        {
            _config = config;
            if (_config.Runtime == VisionCppRuntime.Ncnn)
                _ncnnNet = new NcnnNet(_config.Path, _config.DeviceIndex, _config.UseFp16);
            else if (_config.Runtime == VisionCppRuntime.VisionCpp)
                _visionCppModel = new VisionCppContext(_config.Path, _config.Family, _config.DeviceIndex);
        }


        /// <summary>
        /// Runs the model.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="useSampleSize">if set to <c>true</c> resize the input to the configured sample size.</param>
        /// <returns>A [1, 1, H, W] tensor in the range 0 to 1, the size may differ from the input.</returns>
        public Tensor<float> Run(ImageTensor image, bool useSampleSize = true)
        {
            return _config.Runtime switch
            {
                VisionCppRuntime.Ncnn => RunNcnn(image, useSampleSize),
                VisionCppRuntime.VisionCpp => _visionCppModel.Run(image),
                _ => RunCanny(image)
            };
        }


        /// <summary>
        /// Releases the native models.
        /// </summary>
        public void Dispose()
        {
            _ncnnNet?.Dispose();
            _ncnnNet = null;
            _visionCppModel?.Dispose();
            _visionCppModel = null;
        }


        /// <summary>
        /// Runs the ncnn model.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="useSampleSize">if set to <c>true</c> resize the input to the configured sample size.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private Tensor<float> RunNcnn(ImageTensor image, bool useSampleSize)
        {
            var input = image;
            if (useSampleSize && _config.SampleSize > 0)
            {
                if (input.Width != _config.SampleSize || input.Height != _config.SampleSize)
                    input = input.ResizeImage(_config.SampleSize, _config.SampleSize, ResizeMode.Stretch);
            }
            else if (_config.SizeMultiple > 1)
            {
                var width = Math.Max(_config.SizeMultiple, input.Width / _config.SizeMultiple * _config.SizeMultiple);
                var height = Math.Max(_config.SizeMultiple, input.Height / _config.SizeMultiple * _config.SizeMultiple);
                if (input.Width != width || input.Height != height)
                    input = input.ResizeImage(width, height, ResizeMode.Stretch);
            }

            var inputTensor = TensorHelper.CreateInput(input, _config.InputScale, _config.InputMean, false);
            var results = _ncnnNet.Run([new NcnnInput(_config.InputName, inputTensor)], _config.OutputName);
            var output = results[0];
            if (output.Rank != 4 || output.Dimensions[1] != 1)
                throw new InvalidOperationException($"Unexpected output shape [{string.Join(", ", output.Dimensions.ToArray())}] from '{_config.Path}'");

            return output;
        }


        /// <summary>
        /// Runs the OpenCV Canny edge detector.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private Tensor<float> RunCanny(ImageTensor image)
        {
            var width = image.Width;
            var height = image.Height;
            var gray = GetGray(image);
            fixed (byte* grayPtr = gray)
            {
                using (var input = Mat.FromPixelData(height, width, MatType.CV_8UC1, (nint)grayPtr, width))
                using (var edges = new Mat())
                {
                    Cv2.Canny(input, edges, _config.CannyLowThreshold, _config.CannyHighThreshold);
                    return TensorHelper.ReadMap(edges.Data, edges.Step(), width, height);
                }
            }
        }


        /// <summary>
        /// Converts the image to 8 bit greyscale.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <returns>System.Byte[].</returns>
        private static byte[] GetGray(ImageTensor image)
        {
            var width = image.Width;
            var height = image.Height;
            var pixelCount = width * height;
            var data = image.Memory;
            var gray = new byte[pixelCount];
            Parallel.For(0, height, y =>
            {
                var source = data.Span;
                for (int i = y * width; i < (y + 1) * width; i++)
                {
                    var luminance = 0.299f * source[i] + 0.587f * source[pixelCount + i] + 0.114f * source[2 * pixelCount + i];
                    gray[i] = luminance.DenormalizeToByte();
                }
            });
            return gray;
        }
    }
}
