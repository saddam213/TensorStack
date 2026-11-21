using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Audio;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using static TensorStack.Media.MediaManager;

namespace TensorStack.Media.Audio
{
    public static class AudioManager
    {
        /// <summary>
        /// Loads the audio information.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <returns>The audio information, null when the file has no audio or can't be read.</returns>
        public static AudioInfo LoadInfo(string filename)
        {
            return ReadInfo(filename);
        }


        /// <summary>
        /// Loads the audio information asynchronously.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The audio information, null when the file has no audio or can't be read.</returns>
        public static async Task<AudioInfo> LoadInfoAsync(string filename, CancellationToken cancellationToken = default)
        {
            return await ReadInfoAsync(filename, cancellationToken);
        }


        /// <summary>
        /// Loads the audio track of an audio or video file, converted to the sample rate and channels.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <exception cref="System.Exception">The file has no audio, or ffmpeg failed</exception>
        public static AudioTensor LoadTensor(string filename, int sampleRate = 16000, int channels = 1)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
            using (var ffmpeg = CreateReader(filename, sampleRate, channels, default))
            {
                return CreateAudioTensor(filename, ReadOutput(ffmpeg), channels, sampleRate);
            }
        }


        /// <summary>
        /// Loads the audio track of an audio or video file asynchronously, converted to the sample rate and channels.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">The file has no audio, or ffmpeg failed</exception>
        public static async Task<AudioTensor> LoadTensorAsync(string filename, int sampleRate = 16000, int channels = 1, CancellationToken cancellationToken = default)
        {
            return await ReadTensorAsync(filename, sampleRate, channels, default, cancellationToken);
        }


        /// <summary>
        /// Loads the audio track asynchronously, decoding stops at the maximum duration.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="maxDuration">The maximum duration to decode, null for all.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">The file has no audio, or ffmpeg failed</exception>
        internal static async Task<AudioTensor> ReadTensorAsync(string filename, int sampleRate, int channels, TimeSpan? maxDuration, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
            using (var ffmpeg = CreateReader(filename, sampleRate, channels, maxDuration))
            {
                return CreateAudioTensor(filename, await ReadOutputAsync(ffmpeg, cancellationToken), channels, sampleRate);
            }
        }


        /// <summary>
        /// Saves the audio to file.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="audioTensor">The audio tensor.</param>
        public static void SaveAudio(string filename, AudioTensor audioTensor)
        {
            WriteAudio(filename, audioTensor);
        }


        /// <summary>
        /// Adds the audio from source video to target video.
        /// </summary>
        /// <param name="targetVideoFile">The target video file.</param>
        /// <param name="sourceVideoFile">The source video file.</param>
        public static void AddAudio(string targetVideoFile, string sourceVideoFile)
        {
            MuxAudio(targetVideoFile, sourceVideoFile);
        }


        /// <summary>
        /// Adds the audio from source video to target video asynchronously.
        /// </summary>
        /// <param name="targetVideoFile">The target video file.</param>
        /// <param name="sourceVideoFile">The source video file.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task AddAudioAsync(string targetVideoFile, string sourceVideoFile, CancellationToken cancellationToken = default)
        {
            await MuxAudioAsync(targetVideoFile, sourceVideoFile, cancellationToken);
        }


        /// <summary>
        /// Mixes the AudioTimeline and adds it to the target video asynchronously, replacing any audio it has.
        /// </summary>
        /// <param name="targetVideoFile">The target video file.</param>
        /// <param name="audioTimeline">The audio timeline.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task AddAudioAsync(string targetVideoFile, AudioTimeline audioTimeline, CancellationToken cancellationToken = default)
        {
            var audioFile = default(string);
            try
            {
                audioFile = await CreateAudioTimelineAsync(audioTimeline, cancellationToken);
                await MuxAudioAsync(targetVideoFile, audioFile, cancellationToken);
            }
            finally
            {
                FileHelper.DeleteFile(audioFile);
            }
        }


        /// <summary>
        /// Writes the AudioTensor to file.
        /// </summary>
        /// <param name="audioOutputFile">The audio output file.</param>
        /// <param name="audioTensor">The audio tensor.</param>
        private static void WriteAudio(string audioOutputFile, AudioTensor audioTensor)
        {
            using (var ffmpeg = CreateWriter(audioOutputFile, audioTensor.SampleRate, audioTensor.Channels))
            {
                var audioBuffer = CreateAudioBuffer(audioTensor);
                Run(ffmpeg, audioStream => audioStream.Write(audioBuffer));
            }
        }


        /// <summary>
        /// Writes the AudioTensor to file asynchronously.
        /// </summary>
        /// <param name="audioOutputFile">The audio output file.</param>
        /// <param name="audioTensor">The audio tensor.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal static async Task WriteAudioAsync(string audioOutputFile, AudioTensor audioTensor, CancellationToken cancellationToken = default)
        {
            using (var ffmpeg = CreateWriter(audioOutputFile, audioTensor.SampleRate, audioTensor.Channels))
            {
                var audioBuffer = CreateAudioBuffer(audioTensor);
                await RunAsync(ffmpeg, audioStream => audioStream.WriteAsync(audioBuffer, cancellationToken).AsTask(), cancellationToken);
            }
        }


        /// <summary>
        /// Muxes the audio track of the source into the target video, the video is not encoded again.
        /// The audio is encoded as AAC and padded or trimmed to the video length, nothing is done if the source has no audio.
        /// </summary>
        /// <param name="targetVideoFile">The target video file.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio from.</param>
        /// <exception cref="System.IO.FileNotFoundException">Audio source not found</exception>
        internal static void MuxAudio(string targetVideoFile, string audioSourceFile)
        {
            if (!File.Exists(audioSourceFile))
                throw new FileNotFoundException("Audio source not found", audioSourceFile);

            // No audio track
            if (ReadInfo(audioSourceFile) == null)
                return;

            var tempFile = GetTempFileName(targetVideoFile);
            try
            {
                using (var ffmpeg = CreateMuxer(targetVideoFile, audioSourceFile, tempFile))
                    Run(ffmpeg);

                File.Move(tempFile, targetVideoFile, true);
            }
            finally
            {
                FileHelper.QueueDeleteFile(tempFile);
            }
        }


        /// <summary>
        /// Muxes the audio track of the source into the target video asynchronously, the video is not encoded again.
        /// The audio is encoded as AAC and padded or trimmed to the video length, nothing is done if the source has no audio.
        /// </summary>
        /// <param name="targetVideoFile">The target video file.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio from.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.IO.FileNotFoundException">Audio source not found</exception>
        internal static async Task MuxAudioAsync(string targetVideoFile, string audioSourceFile, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(audioSourceFile))
                throw new FileNotFoundException("Audio source not found", audioSourceFile);

            // No audio track
            if (await ReadInfoAsync(audioSourceFile, cancellationToken) == null)
                return;

            var tempFile = GetTempFileName(targetVideoFile);
            try
            {
                using (var ffmpeg = CreateMuxer(targetVideoFile, audioSourceFile, tempFile))
                    await RunAsync(ffmpeg, default, cancellationToken);

                File.Move(tempFile, targetVideoFile, true);
            }
            finally
            {
                FileHelper.QueueDeleteFile(tempFile);
            }
        }


        /// <summary>
        /// Reads the information.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <returns>AudioInfo.</returns>
        internal static AudioInfo ReadInfo(string filename)
        {
            try
            {
                using (var ffprobe = CreateMetadata(filename))
                {
                    return ParseInfo(filename, Encoding.UTF8.GetString(ReadOutput(ffprobe)));
                }
            }
            catch (Exception)
            {
                // No audio stream, or not a media file
                return null;
            }
        }


        /// <summary>
        /// Reads the information asynchronously.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal static async Task<AudioInfo> ReadInfoAsync(string filename, CancellationToken cancellationToken = default)
        {
            try
            {
                using (var ffprobe = CreateMetadata(filename))
                {
                    return ParseInfo(filename, Encoding.UTF8.GetString(await ReadOutputAsync(ffprobe, cancellationToken)));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // No audio stream, or not a media file
                return null;
            }
        }


        /// <summary>
        /// Parses the information.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="jsonString">The json string.</param>
        /// <returns>AudioInfo.</returns>
        /// <exception cref="System.Exception">Failed to parse audio stream metadata</exception>
        private static AudioInfo ParseInfo(string filename, string jsonString)
        {
            var metadata = JsonSerializer.Deserialize<AudioMetadata>(jsonString);
            var stream = metadata.Streams.FirstOrDefault(x => x.Type == "audio");
            if (stream is null)
                throw new Exception("Failed to parse audio stream metadata");

            // Duration, Matroska/WebM streams have none so the container duration is used.
            // The sample count is computed, duration_ts is in time base units which are only samples for some formats (MP3 uses 1/14112000)
            var durationSeconds = stream.DurationSeconds > 0 ? stream.DurationSeconds : metadata.Format?.DurationSeconds ?? 0;
            return new AudioInfo
            {
                FileName = filename,
                AudioCodec = stream.CodecName,
                Channels = stream.Channels,
                SampleRate = stream.SampleRate,
                Samples = (long)Math.Round(durationSeconds * stream.SampleRate),
                Duration = TimeSpan.FromSeconds(durationSeconds),
            };
        }


        /// <summary>
        /// Creates the interleaved F32 PCM buffer for ffmpeg, AudioTensor data is already interleaved.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        internal static byte[] CreateAudioBuffer(AudioTensor audioTensor)
        {
            var source = audioTensor.Span;
            var buffer = new byte[checked(source.Length * sizeof(float))];
            var destination = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
            for (int i = 0; i < source.Length; i++)
            {
                destination[i] = Math.Clamp(source[i], -1f, 1f);
            }
            return buffer;
        }


        /// <summary>
        /// Creates the audio tensor from interleaved F32 PCM audio.
        /// </summary>
        /// <param name="filename">The source filename, for the error message.</param>
        /// <param name="audioBytes">The interleaved F32 PCM audio bytes.</param>
        /// <param name="channels">The number of channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <exception cref="System.Exception">The file has no audio</exception>
        private static AudioTensor CreateAudioTensor(string filename, byte[] audioBytes, int channels, int sampleRate)
        {
            var source = MemoryMarshal.Cast<byte, float>(audioBytes.AsSpan(0, audioBytes.Length - audioBytes.Length % (sizeof(float) * channels)));
            if (source.IsEmpty)
                throw new Exception($"No audio found in '{Path.GetFileName(filename)}'.");

            return new AudioTensor(source.ToArray(), channels, sampleRate);
        }


        /// <summary>
        /// Create audio timeline
        /// </summary>
        /// <param name="audioOutput">The audio output.</param>
        /// <param name="audioTimeline">The audio timeline.</param>
        public static async Task<string> CreateAudioTimelineAsync(AudioTimeline audioTimeline, CancellationToken cancellationToken = default)
        {
            try
            {
                // M4A intermediates, ADTS .aac can't signal the encoder delay and adds 1024 samples per stage
                var audioOutput = GetTempFileName("m4a");
                foreach (var audioSegment in audioTimeline.Segments)
                {
                    await ExtractAudioAsync(audioTimeline, audioSegment, cancellationToken);
                }

                await JoinSegmentsAsync(audioTimeline, audioOutput, cancellationToken);
                return audioOutput;
            }
            finally
            {
                foreach (var segment in audioTimeline.Segments)
                {
                    FileHelper.DeleteFile(segment.FileName);
                    segment.FileName = null;
                }
            }
        }


        /// <summary>
        /// Extract audio from AudioSegment source
        /// </summary>
        /// <param name="audioTimeline">The audio timeline.</param>
        /// <param name="audioSegment">The audio segment.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task ExtractAudioAsync(AudioTimeline audioTimeline, AudioSegment audioSegment, CancellationToken cancellationToken)
        {
            var start = audioSegment.Start;
            var overlap = audioTimeline.Overlap;
            var duration = audioSegment.Duration;
            var overlapSeconds = overlap.TotalSeconds;
            var preRoll = GetPreRoll(audioTimeline, audioSegment);
            var filterList = new List<string> { "aresample=async=1" };

            // 1. Handle the Start (The "Head"), the pre-roll is limited to the audio before the start
            if (preRoll > TimeSpan.Zero)
            {
                start = start.Subtract(preRoll);
                duration = duration.Add(preRoll);
                filterList.Add(string.Create(CultureInfo.InvariantCulture, $"afade=t=in:st=0:d={preRoll.TotalSeconds:F3}:curve=tri"));
            }

            // 2. Handle the End (The "Tail")
            if (!audioSegment.IsLast)
            {
                duration = duration.Add(overlap);
                filterList.Add(string.Create(CultureInfo.InvariantCulture, $"afade=t=out:st={duration.TotalSeconds - overlapSeconds:F3}:d={overlapSeconds:F3}:curve=tri"));
            }

            // 3. Pad with silence to the full duration, a range with no audio would write an empty file
            filterList.Insert(1, string.Create(CultureInfo.InvariantCulture, $"apad=whole_dur={duration.TotalSeconds:F3}"));

            var filterString = string.Join(",", filterList);
            audioSegment.FileName = GetTempFileName("m4a");
            var arguments = $"-ss {start} -t {duration} -i \"{audioSegment.Source}\" -vn -af \"{filterString}\" -c:a {audioTimeline.Codec} -ar {audioTimeline.SampleRate} -ac {audioTimeline.Channels} -b:a {audioTimeline.Bitrate} -y \"{audioSegment.FileName}\"";
            await ExecuteFFMPEGAsync(arguments, cancellationToken);
        }


        /// <summary>
        /// Gets the audio extracted before a segment's start for the crossfade, none for the first segment,
        /// limited to the source audio before the start and to the timeline position before it.
        /// </summary>
        /// <param name="audioTimeline">The audio timeline.</param>
        /// <param name="audioSegment">The audio segment.</param>
        private static TimeSpan GetPreRoll(AudioTimeline audioTimeline, AudioSegment audioSegment)
        {
            if (audioSegment.IsFirst)
                return TimeSpan.Zero;

            var preRoll = audioTimeline.Overlap;
            if (audioSegment.Start < preRoll)
                preRoll = audioSegment.Start;
            if (audioSegment.Position < preRoll)
                preRoll = audioSegment.Position;

            return preRoll < TimeSpan.Zero ? TimeSpan.Zero : preRoll;
        }


        /// <summary>
        /// Join audio segments into sinle audio file.
        /// </summary>
        /// <param name="audioTimeline">The audio timeline.</param>
        /// <param name="audioOutput">The audio output.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task JoinSegmentsAsync(AudioTimeline audioTimeline, string audioOutput, CancellationToken cancellationToken)
        {
            var inputs = "";
            var mixLabels = "[canvas]";
            var filter = string.Create(CultureInfo.InvariantCulture, $"anullsrc=channel_layout={audioTimeline.ChannelStr}:sample_rate={audioTimeline.SampleRate}:duration={audioTimeline.Duration.TotalSeconds:F3}[canvas];");
            for (int i = 0; i < audioTimeline.Segments.Count; i++)
            {
                inputs += $"-i \"{audioTimeline.Segments[i].FileName}\" ";

                // TimelinePosition, shifted back by the pre-roll the segment was extracted with
                var segment = audioTimeline.Segments[i];
                var startPointMs = Math.Max(0, segment.Position.TotalMilliseconds - GetPreRoll(audioTimeline, segment).TotalMilliseconds);

                // 3. Delay the clip to its spot on the timeline
                filter += string.Create(CultureInfo.InvariantCulture, $"[{i}:a]adelay={startPointMs:F0}|{startPointMs:F0}[a{i + 1}];");
                mixLabels += $"[a{i + 1}]";
            }

            filter += $"{mixLabels}amix=inputs={audioTimeline.Segments.Count + 1}:duration=first:dropout_transition=0:normalize=0[outa]";
            var arguments = $"{inputs} -filter_complex \"{filter}\" -map \"[outa]\" -c:a {audioTimeline.Codec} -ar {audioTimeline.SampleRate} -ac {audioTimeline.Channels} -b:a {audioTimeline.Bitrate} -y \"{audioOutput}\"";
            await ExecuteFFMPEGAsync(arguments, cancellationToken);
        }


        /// <summary>
        /// Saves the audio stream to file, converting the sample rate and channels.
        /// </summary>
        /// <param name="audioFile">The audio file.</param>
        /// <param name="audioStream">The audio stream.</param>
        /// <param name="sampleRateOverride">The sample rate override.</param>
        /// <param name="channelsOverride">The channels override.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal static async Task SaveAudioStreamAsync(string audioFile, AudioInputStream audioStream, float? sampleRateOverride, int? channelsOverride, CancellationToken cancellationToken)
        {
            // Headerless PCM files must have the format, rate and channels defined before -i, a WAV file has a header
            var inputArgs = string.Empty;
            var extension = Path.GetExtension(audioStream.SourceFile);
            if (extension.Equals(".pcm", StringComparison.OrdinalIgnoreCase) || extension.Equals(".raw", StringComparison.OrdinalIgnoreCase))
                inputArgs = $"-f s16le -ar {audioStream.SampleRate} -ac {audioStream.Channels} ";

            var channels = channelsOverride ?? audioStream.Channels;
            var sampleRate = sampleRateOverride ?? audioStream.SampleRate;
            var arguments = string.Create(CultureInfo.InvariantCulture, $"{inputArgs}-i \"{audioStream.SourceFile}\" -ar {sampleRate:F0} -ac {channels} -y \"{audioFile}\"");
            await ExecuteFFMPEGAsync(arguments, cancellationToken);
        }


        #region FFMPEG / FFProbe


        internal static Process CreateReader(string inputFile, int sampleRate, int channels, TimeSpan? maxDuration)
        {
            // Interleaved F32 PCM, -vn skips decoding the video of a video file, -t stops decoding at the duration
            // aresample fills a late audio start with silence so the audio stays aligned to the video
            var duration = maxDuration.HasValue ? string.Create(CultureInfo.InvariantCulture, $"-t {maxDuration.Value.TotalSeconds:F3} ") : string.Empty;
            return CreateProcess(FFMpegPath, $"-hide_banner -loglevel error -i \"{inputFile}\" -vn -af aresample=async=1:first_pts=0 {duration}-f f32le -acodec pcm_f32le -ac {channels} -ar {sampleRate} pipe:1");
        }


        internal static Process CreateWriter(string audioOutputFile, int sampleRate, int channels)
        {
            return CreateProcess(FFMpegPath, $"-hide_banner -loglevel error -y -f f32le -ac {channels} -ar {sampleRate} -i pipe:0 \"{audioOutputFile}\"");
        }


        internal static Process CreateMuxer(string targetVideo, string audioSource, string tempFile)
        {
            // apad with -shortest pads short audio with silence and trims long audio, the video keeps its length
            return CreateProcess(FFMpegPath, $"-hide_banner -loglevel error -i \"{targetVideo}\" -i \"{audioSource}\" -map 0:v:0 -map 1:a:0 -c:v copy -c:a aac -b:a 192k -af apad -shortest -y \"{tempFile}\"");
        }


        internal static Process CreateMetadata(string inputFile)
        {
            return CreateProcess(FFProbePath, $"-v quiet -print_format json -show_format -show_streams \"{inputFile}\"");
        }


        internal record AudioMetadata
        {
            [JsonPropertyName("format")]
            public AudioFormat Format { get; set; }

            [JsonPropertyName("streams")]
            public List<AudioStream> Streams { get; set; }
        }

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        internal record AudioFormat
        {
            [JsonPropertyName("filename")]
            public string FileName { get; set; }

            [JsonPropertyName("nb_streams")]
            public int StreamCount { get; set; }

            [JsonPropertyName("format_name")]
            public string FormatName { get; set; }

            [JsonPropertyName("format_long_name")]
            public string FormatLongName { get; set; }

            [JsonPropertyName("size")]
            public long Size { get; set; }

            [JsonPropertyName("bit_rate")]
            public long BitRate { get; set; }

            [JsonPropertyName("duration")]
            public double DurationSeconds { get; set; }
        }

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        internal record AudioStream
        {
            [JsonPropertyName("codec_type")]
            public string Type { get; set; }

            [JsonPropertyName("codec_name")]
            public string CodecName { get; set; }

            [JsonPropertyName("codec_long_name")]
            public string CodecLongName { get; set; }

            [JsonPropertyName("sample_fmt")]
            public string SampleFormat { get; set; }

            [JsonPropertyName("sample_rate")]
            public int SampleRate { get; set; }

            [JsonPropertyName("channels")]
            public int Channels { get; set; }

            [JsonPropertyName("bits_per_sample")]
            public int BitsPerSample { get; set; }

            [JsonPropertyName("bit_rate")]
            public long BitRate { get; set; }

            [JsonPropertyName("duration")]
            public double DurationSeconds { get; set; }
        }

        #endregion
    }
}
