using TensorStack.Common;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Configuration for image to map extractors and background models.
    /// </summary>
    public record ExtractorConfig : VisionModelConfig
    {
        public VisionCppRuntime Runtime { get; init; }
        public VisionCppModelFamily Family { get; init; }
        public int SampleSize { get; init; }
        public int SizeMultiple { get; init; }
        public string InputName { get; init; } = "in0";
        public string OutputName { get; init; } = "out0";
                public float InputScale { get; init; } = 1f;
        public float[] InputMean { get; init; }
        public Normalization OutputNormalization { get; init; } = Normalization.OneToOne;
        public int CannyLowThreshold { get; init; } = 100;
        public int CannyHighThreshold { get; init; } = 200;
    }
}
