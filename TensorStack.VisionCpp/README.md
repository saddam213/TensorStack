# TensorStack.VisionCpp

.NET wrapper for [vision.cpp](https://github.com/Acly/vision.cpp) and [ncnn](https://github.com/Tencent/ncnn), providing image extractors (edges, line art, depth, background removal, whole-body pose) and video frame interpolation on CPU or Vulkan.

| Pipeline | Runtime | Models |
|---|---|---|
| `ExtractorPipeline` | ncnn, vision.cpp, OpenCV | HED, Informative Drawings, Depth Anything V2, Canny |
| `BackgroundPipeline` | ncnn, vision.cpp | RMBG 1.4, BiRefNet |
| `PosePipeline` | ncnn | YOLOX + DWPose (body, hands, face) |
| `InterpolationPipeline` | ncnn | RIFE v4 |

The native libraries are downloaded by `VisionCppBackend` on first use.
