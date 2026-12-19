using System;
using System.Diagnostics;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// Turns the stages an image, song or video reports as they start into progress: a step is reported when the next stage starts.
    /// </summary>
    internal sealed class StageProgress
    {
        private readonly IProgress<PipelineProgress> _progress;
        private int _stepCount;
        private readonly Func<ImageTensor> _getPreview;
        private long _stepTimestamp;
        private int _stepsReported;
        private bool _isDecodeReported;

        /// <summary>
        /// Initializes a new instance of the <see cref="StageProgress"/> class.
        /// </summary>
        /// <param name="progress">The progress callback, null for none.</param>
        /// <param name="stepCount">The denoising steps the model runs.</param>
        /// <param name="getPreview">Gets the preview after a step, null for a model without previews.</param>
        public StageProgress(IProgress<PipelineProgress> progress, int stepCount, Func<ImageTensor> getPreview = null)
        {
            _progress = progress;
            _stepCount = stepCount;
            _getPreview = getPreview;
            _stepTimestamp = Stopwatch.GetTimestamp();
        }


        /// <summary>
        /// Called as a stage starts: text, encode, step or decode. The decoder can report its progress, the stage is shown once.
        /// </summary>
        /// <param name="stage">The stage.</param>
        /// <param name="index">The step about to run, for the step stage.</param>
        /// <param name="count">The number of steps, for the step stage.</param>
        public void OnStage(string stage, int index, int count)
        {
            // An image to image runs the last steps only: the count the model reports
            if (stage == "step" && count > 0)
                _stepCount = count;

            switch (stage)
            {
                case "text":
                    Report("TextEncoder", 0, 0, 0);
                    break;
                case "encode":
                    Report("Encoder", 0, 0, 0);
                    break;
                case "step" when index == 0:
                    _stepTimestamp = Stopwatch.GetTimestamp();
                    Report("Transformer", 0, _stepCount, 0);
                    break;
                case "step":
                    ReportSteps(index);
                    break;
                case "decode" when !_isDecodeReported:
                    _isDecodeReported = true;
                    ReportSteps(_stepCount);
                    Report("AutoEncoder", 0, 0, 0);
                    break;
            }
        }


        /// <summary>
        /// Reports the steps completed since the last report, with the preview after them.
        /// </summary>
        /// <param name="completed">The steps completed.</param>
        private void ReportSteps(int completed)
        {
            if (completed <= _stepsReported)
                return;

            _stepsReported = completed;
            Report("Step", completed, _stepCount, (float)Stopwatch.GetElapsedTime(_stepTimestamp).TotalMilliseconds, _getPreview?.Invoke());
            _stepTimestamp = Stopwatch.GetTimestamp();
        }


        /// <summary>
        /// Reports a stage or step as progress.
        /// </summary>
        /// <param name="subkey">The stage: TextEncoder, Encoder, Transformer, Step or AutoEncoder.</param>
        /// <param name="value">The steps completed.</param>
        /// <param name="maximum">The step count, zero for a stage without steps.</param>
        /// <param name="elapsed">The elapsed milliseconds of the step.</param>
        /// <param name="preview">The preview of the image after the step, null for none.</param>
        private void Report(string subkey, int value, int maximum, float elapsed, ImageTensor preview = null)
        {
            _progress?.Report(new PipelineProgress
            {
                Key = "Generate",
                Subkey = subkey,
                Value = value,
                Maximum = maximum,
                Elapsed = elapsed,
                Timestamp = DateTime.UtcNow,
                Tensors = preview is null ? null : [preview]
            });
        }
    }
}
