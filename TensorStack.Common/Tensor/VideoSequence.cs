using System;

namespace TensorStack.Common.Tensor
{
    public class VideoSequence
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="VideoSequence"/> class.
        /// </summary>
        /// <param name="frames">The frames.</param>
        /// <param name="frameRate">The frame rate.</param>
        public VideoSequence(ImageTensor[] frames, float frameRate)
        {
            if (frames == null || frames.Length == 0)
                throw new ArgumentException("A video sequence must have at least one frame.", nameof(frames));

            Frames = frames;
            FrameRate = frameRate;
            Width = Frames[0].Width;
            Height = Frames[0].Height;
            Duration = TimeSpan.FromSeconds(frames.Length / frameRate);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="VideoSequence"/> class.
        /// </summary>
        /// <param name="frames">The frames.</param>
        /// <param name="frameRate">The frame rate.</param>
        /// <param name="audio">The audio.</param>
        public VideoSequence(ImageTensor[] frames, float frameRate, AudioTensor audio)
            : this(frames, frameRate)
        {
            Audio = audio;
        }

        public int Width { get; }
        public int Height { get; }
        public float FrameRate { get; }
        public TimeSpan Duration { get; }
        public AudioTensor Audio { get; }
        public ImageTensor[] Frames { get; }
        public int FrameCount => Frames?.Length ?? 0;
        public bool HasAudio => Audio != null;
        public int SampleRate => Audio?.SampleRate ?? 0;


        /// <summary>
        /// Gets a sequence from the start, the audio is trimmed to match.
        /// </summary>
        /// <param name="duration">The duration.</param>
        public VideoSequence GetSequence(TimeSpan duration)
        {
            return GetSequence(TimeSpan.Zero, duration);
        }


        /// <summary>
        /// Gets a sequence, the audio is trimmed to match.
        /// </summary>
        /// <param name="start">The start.</param>
        /// <param name="duration">The duration.</param>
        public VideoSequence GetSequence(TimeSpan start, TimeSpan duration)
        {
            var startFrame = (int)Math.Round(start.TotalSeconds * FrameRate);
            var frameCount = (int)Math.Round(duration.TotalSeconds * FrameRate);
            return GetSequence(startFrame, frameCount);
        }


        /// <summary>
        /// Gets a sequence of frames from the start, the audio is trimmed to match.
        /// </summary>
        /// <param name="frameCount">The frame count.</param>
        public VideoSequence GetSequence(int frameCount)
        {
            return GetSequence(0, frameCount);
        }


        /// <summary>
        /// Gets a sequence of frames, the audio is trimmed to match.
        /// </summary>
        /// <param name="startFrame">The start frame.</param>
        /// <param name="frameCount">The frame count.</param>
        /// <exception cref="System.ArgumentOutOfRangeException">The range is outside the sequence</exception>
        public VideoSequence GetSequence(int startFrame, int frameCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(startFrame);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
            if (startFrame + frameCount > FrameCount)
                throw new ArgumentOutOfRangeException(nameof(frameCount));

            var frames = Frames[startFrame..(startFrame + frameCount)];
            var audio = GetAudioSequence(startFrame / FrameRate, frameCount / FrameRate);
            return new VideoSequence(frames, FrameRate, audio);
        }


        /// <summary>
        /// Gets the audio for a range of the sequence, null when there is no audio or the range is past the end of the audio.
        /// </summary>
        /// <param name="startSeconds">The start seconds.</param>
        /// <param name="lengthSeconds">The length seconds.</param>
        private AudioTensor GetAudioSequence(float startSeconds, float lengthSeconds)
        {
            if (Audio == null || startSeconds >= Audio.Duration.TotalSeconds)
                return null;

            return Audio.GetSequence(startSeconds, lengthSeconds);
        }
    }
}
