namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// The denoising algo of an image SF_SAMPLER_* of StrixFlow.h.
    /// </summary>
    public enum SamplerType
    {
        Default = 0,
        Euler = 1,
        DPMPlusPlus2M = 2,
        EulerAncestral = 3,
        Heun = 4,
        DPM2 = 5,
        DPMPlusPlus2SAncestral = 6,
        DPMPlusPlus2Mv2 = 7,
        IPNDM = 8,
        IPNDMV = 9,
        LCM = 10,
        TCD = 11,
        ResidualMultistep = 12,
        Residual2S = 13,
        ERSDE = 14,
        EulerCFGPP = 15,
        EulerAncestralCFGPP = 16,
        EulerGE = 17,
        DPMPlusPlus2MSDE = 18,
        DPMPlusPlus2MSDEBT = 19,
        LMS = 20
    }
}
