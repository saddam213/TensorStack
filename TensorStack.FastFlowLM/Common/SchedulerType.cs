namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// Which sigmas the denoising steps run at, SF_SCHEDULER_* of StrixFlow.h.
    /// </summary>
    public enum SchedulerType
    {
        Default = 0,
        Smoothstep = 1,
        Discrete = 2,
        Karras = 3,
        Exponential = 4,
        SGMUniform = 5,
        Simple = 6,
        KLOptimal = 7,
        LCM = 8,
        BongTangent = 9,
        Beta = 10
    }
}
