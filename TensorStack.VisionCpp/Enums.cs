namespace TensorStack.VisionCpp
{
    /// <summary>
    /// The runtime a Vision.cpp model is executed with.
    /// </summary>
    public enum VisionCppRuntime
    {
        Ncnn = 0,
        VisionCpp = 1,
        OpenCV = 2
    }


    /// <summary>
    /// The vision.cpp model family, values match the native model_family enum.
    /// </summary>
    public enum VisionCppModelFamily
    {
        SegmentAnything = 0,
        BiRefNet = 1,
        DepthAnything = 2
    }


    /// <summary>
    /// The background removal mode.
    /// </summary>
    public enum BackgroundMode
    {
        MaskBackground = 0,
        MaskForeground = 1,
        RemoveBackground = 10,
        RemoveForeground = 11,
    }
}
