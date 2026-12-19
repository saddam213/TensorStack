using System;
using System.Collections.Generic;
using System.Linq;

namespace TensorStack.FastFlowLM.Common
{
    /// <summary>
    /// The transcript of audio that is still arriving.
    /// </summary>
    internal sealed class LiveTranscript
    {
        private const float StepSeconds = 1f;
        private const float PauseSeconds = 0.6f;
        private const float MinimumSeconds = 2f;
        private const float MaximumSeconds = 20f;
        private const float KeptSilenceSeconds = 0.3f;
        private const float FrameSeconds = 0.05f;
        private const float SilenceLevel = 0.003f;
        private const float SpeechRatio = 3f;
        private const float NoiseRise = 1.02f;
        private const int AlignedWords = 3;
        private const char FirstUnspacedCharacter = (char)0x2E80; // Chinese and Japanese, written without spaces between words
        private const char FirstKoreanCharacter = (char)0xAC00; // Korean, the one script in that range that has spaces
        private const char LastKoreanCharacter = (char)0xD7FF;
        private readonly List<float> _samples = new List<float>();
        private readonly int _sampleRate;
        private readonly List<string> _returnedKeys = new List<string>();
        private string[] _previousWords = [];
        private float _noiseLevel = float.MaxValue;
        private int _measuredSamples;
        private int _speechSamples;
        private int _trailingSilenceSamples;
        private int _transcribedSamples;
        private char _lastCharacter;

        /// <summary>
        /// Initializes a new instance of the <see cref="LiveTranscript"/> class.
        /// </summary>
        /// <param name="sampleRate">The sample rate of the audio.</param>
        public LiveTranscript(int sampleRate)
        {
            _sampleRate = sampleRate;
        }

        /// <summary>
        /// Gets the sample rate of the audio.
        /// </summary>
        public int SampleRate => _sampleRate;

        /// <summary>
        /// Gets a value indicating whether enough audio has arrived to transcribe again.
        /// </summary>
        public bool IsUpdateDue => _samples.Count - _transcribedSamples >= StepSeconds * _sampleRate;


        /// <summary>
        /// Adds audio.
        /// </summary>
        /// <param name="samples">The mono samples.</param>
        public void Add(ReadOnlySpan<float> samples)
        {
            _samples.AddRange(samples);

            // Speech is what stands out from the noise of the microphone, measured a frame at a time
            var frameSize = (int)(FrameSeconds * _sampleRate);
            while (_samples.Count - _measuredSamples >= frameSize)
            {
                var sum = 0.0;
                for (int i = _measuredSamples; i < _measuredSamples + frameSize; i++)
                {
                    sum += _samples[i] * _samples[i];
                }

                // The quietest frames are the noise but no less than silence, the level rises slowly so it follows a room that gets louder
                var level = (float)Math.Sqrt(sum / frameSize);
                _noiseLevel = Math.Max(SilenceLevel / SpeechRatio, Math.Min(level, _noiseLevel * NoiseRise));
                _measuredSamples += frameSize;
                if (level > _noiseLevel * SpeechRatio)
                {
                    _speechSamples += frameSize;
                    _trailingSilenceSamples = 0;
                }
                else
                {
                    _trailingSilenceSamples += frameSize;
                }
            }
        }


        /// <summary>
        /// Transcribes the audio since the last pause and returns the text that is new and will not change.
        /// </summary>
        /// <param name="transcribe">Transcribes mono samples.</param>
        /// <param name="isComplete">if set to <c>true</c> no more audio follows, all of the text is returned.</param>
        /// <returns>The text to append to the transcript, empty when there is none yet.</returns>
        public string Update(Func<float[], string> transcribe, bool isComplete)
        {
            if (_samples.Count == 0)
                return string.Empty;

            // Nothing was said, the end of the silence is kept so the start of the next word is not lost
            var seconds = (float)_samples.Count / _sampleRate;
            if (_returnedKeys.Count == 0 && _speechSamples == 0)
            {
                Reset(isComplete ? 0 : Math.Min(_samples.Count, (int)(KeptSilenceSeconds * _sampleRate)));
                return string.Empty;
            }

            // Words
            var text = (transcribe([.. _samples]) ?? string.Empty).Trim();
            var words = GetWords(text);
            _transcribedSamples = _samples.Count;

            // A pause or a long stretch of speech completes the text, until then the words this pass and the last agree on are final
            var isPause = seconds >= MinimumSeconds && _trailingSilenceSamples >= PauseSeconds * _sampleRate;
            var isFinished = isComplete || isPause || seconds >= MaximumSeconds;
            var count = isFinished ? words.Length : GetAgreedCount(words, _previousWords);
            var start = GetReturnedCount(words);
            var result = string.Empty;
            if (count > start)
            {
                result = string.Concat(words[start..count]);
                if (start == 0 && _lastCharacter != default && !IsUnspaced(_lastCharacter) && !IsUnspaced(result[0]))
                    result = " " + result;

                _returnedKeys.AddRange(words[start..count].Select(GetKey));
                _lastCharacter = result[^1];
            }

            _previousWords = words;
            if (isFinished)
                Reset(0);

            return result;
        }


        /// <summary>
        /// Splits a text into words that keep the space before them, a Chinese or Japanese character is a word of its own.
        /// </summary>
        /// <param name="text">The text.</param>
        private static string[] GetWords(string text)
        {
            var words = new List<string>();
            foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var start = 0;
                for (int i = 1; i <= part.Length; i++)
                {
                    if (i < part.Length && !IsUnspaced(part[i - 1]) && !IsUnspaced(part[i]))
                        continue;

                    var word = part[start..i];
                    words.Add(start == 0 && words.Count > 0 ? " " + word : word);
                    start = i;
                }
            }
            return [.. words];
        }


        /// <summary>
        /// Determines whether a character is Chinese or Japanese, which have no spaces between words.
        /// </summary>
        /// <param name="character">The character.</param>
        private static bool IsUnspaced(char character)
        {
            return character >= FirstUnspacedCharacter && !char.IsSurrogate(character) && (character < FirstKoreanCharacter || character > LastKoreanCharacter);
        }


        /// <summary>
        /// Gets the number of words two passes start with in common, compared without case and punctuation.
        /// </summary>
        /// <param name="words">The words of this pass.</param>
        /// <param name="previousWords">The words of the last pass.</param>
        private static int GetAgreedCount(string[] words, string[] previousWords)
        {
            var count = 0;
            while (count < words.Length && count < previousWords.Length && string.Equals(GetKey(words[count]), GetKey(previousWords[count]), StringComparison.OrdinalIgnoreCase))
                count++;

            return count;
        }


        /// <summary>
        /// Gets how many words of a pass were already returned.
        /// </summary>
        /// <param name="words">The words of this pass.</param>
        private int GetReturnedCount(string[] words)
        {
            var returned = _returnedKeys.Count;
            var length = Math.Min(AlignedWords, returned);
            if (length == 0)
                return 0;

            foreach (var offset in (int[])[0, 1, -1, 2, -2, 3, -3])
            {
                var count = returned + offset;
                if (count < length || count > words.Length)
                    continue;

                var isAligned = true;
                for (int i = 1; i <= length && isAligned; i++)
                {
                    isAligned = string.Equals(GetKey(words[count - i]), _returnedKeys[returned - i], StringComparison.OrdinalIgnoreCase);
                }
                if (isAligned)
                    return count;
            }
            return Math.Min(returned, words.Length);
        }


        /// <summary>
        /// Gets the letters and digits of a word, a word that has none is compared as it is.
        /// </summary>
        /// <param name="word">The word.</param>
        private static string GetKey(string word)
        {
            var key = string.Concat(word.Where(char.IsLetterOrDigit));
            return key.Length > 0 ? key : word.Trim();
        }


        /// <summary>
        /// Starts again with the last samples of the audio.
        /// </summary>
        /// <param name="keptCount">The number of samples to keep.</param>
        private void Reset(int keptCount)
        {
            _samples.RemoveRange(0, _samples.Count - keptCount);
            _measuredSamples = _samples.Count;
            _speechSamples = 0;
            _previousWords = [];
            _returnedKeys.Clear();
            _transcribedSamples = 0;
        }
    }
}
