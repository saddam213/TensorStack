using System;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// An error in a Jinja template: syntax the engine does not support, an operation the template language does not allow, or an exception the template raised itself.
    /// </summary>
    public sealed class JinjaException : Exception
    {
        private readonly int _line;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaException"/> class.
        /// </summary>
        /// <param name="message">The message.</param>
        public JinjaException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaException"/> class.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="line">The template line the error was found on.</param>
        public JinjaException(string message, int line)
            : base($"{message} (template line {line})")
        {
            _line = line;
        }

        public int Line => _line;
    }
}
