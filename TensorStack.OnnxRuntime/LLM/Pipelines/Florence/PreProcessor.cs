// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Linq;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.Common.Vision;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Florence
{
    public sealed class PreProcessor
    {
        private readonly FlorenceConfig _configuration;
        private readonly CoordinateScaler _coordinateScaler;
        private readonly CLIPImageOptions _clipFeatureOptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="PreProcessor"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public PreProcessor(FlorenceConfig configuration)
        {
            _configuration = configuration;
            _coordinateScaler = new CoordinateScaler(_configuration.ImageContextWidth, _configuration.ImageContextHeight);
            _clipFeatureOptions = new CLIPImageOptions(configuration.ImageSampleSize, configuration.ImageSampleSize, ResizeMode.Stretch, ResizeMethod.Bicubic)
            {
                // ImageNet mean/std for [0, 1] pixels, adjusted for the [-1, 1] ImageTensor: ((x + 1) / 2 - m) / s == (x - (2m - 1)) / 2s
                Mean = [2f * 0.485f - 1f, 2f * 0.456f - 1f, 2f * 0.406f - 1f],
                StdDev = [2f * 0.229f, 2f * 0.224f, 2f * 0.225f]
            };
        }


        /// <summary>
        /// Gets the task prompt, with the region as &lt;loc_N&gt; tokens for region tasks.
        /// </summary>
        /// <param name="options">The options.</param>
        public string ProcessPrompt(FlorenceOptions options)
        {
            var regionTokens = ConvertCoordinates(options.Region, options.Image);
            var prompt = options.TaskType switch
            {
                TaskType.OCR => "What is the text in the image?",
                TaskType.OCR_WITH_REGION => "What is the text in the image, with regions?",
                TaskType.CAPTION => "What does the image describe?",
                TaskType.DETAILED_CAPTION => "Describe in detail what is shown in the image.",
                TaskType.MORE_DETAILED_CAPTION => "Describe with a paragraph what is shown in the image.",
                TaskType.OD => "Locate the objects with category name in the image.",
                TaskType.DENSE_REGION_CAPTION => "Locate the objects in the image, with their descriptions.",
                TaskType.REGION_PROPOSAL => "Locate the region proposals in the image.",
                TaskType.CAPTION_TO_PHRASE_GROUNDING => $"Locate the phrases in the caption: {options.Prompt}",
                TaskType.REFERRING_EXPRESSION_SEGMENTATION => $"Locate {options.Prompt} in the image with mask",
                TaskType.REGION_TO_SEGMENTATION => $"What is the polygon mask of region {regionTokens}",
                TaskType.OPEN_VOCABULARY_DETECTION => $"Locate {options.Prompt} in the image.",
                TaskType.REGION_TO_CATEGORY => $"What is the region {regionTokens}?",
                TaskType.REGION_TO_DESCRIPTION => $"What does the region {regionTokens} describe?",
                TaskType.REGION_TO_OCR => $"What text is in the region {regionTokens}?",
                _ => options.Prompt
            };
            return prompt;
        }


        /// <summary>
        /// Resizes and normalizes the image to the vision encoder pixel values.
        /// </summary>
        /// <param name="options">The options.</param>
        public ImageTensor ProcessImage(FlorenceOptions options)
        {
            return CLIPImage.Process(options.Image, _clipFeatureOptions);
        }


        /// <summary>
        /// Converts the specified region to Prompt token values `loc_xxx`
        /// </summary>
        /// <param name="region">The region.</param>
        /// <param name="sourceImage">The source image.</param>
        /// <returns>System.String.</returns>
        public string ConvertCoordinates(CoordinateBox<float> region, ImageTensor sourceImage)
        {
            if (region == default)
                return null;

            var scaledRegion = _coordinateScaler.ScaleDown([region], sourceImage).First();
            return $"<loc_{scaledRegion.MinX}><loc_{scaledRegion.MinY}><loc_{scaledRegion.MaxX}><loc_{scaledRegion.MaxY}>";
        }

    }
}