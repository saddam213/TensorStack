using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// Tool that gives the model the current date and time.
    /// </summary>
    public sealed class DateTimeTool : ToolBase
    {
        /// <summary>
        /// Gets the tool name.
        /// </summary>
        public override string Name => "datetime";

        /// <summary>
        /// Gets the tool description.
        /// </summary>
        public override string Description => "Get the current local date and time, including the day of the week, time zone, UTC time, and UTC offset.";

        /// <summary>
        /// Gets the instructions on when to use the tool.
        /// </summary>
        public override string Instructions => "Use this tool when you need accurate current date or time information.";


        /// <summary>
        /// Executes a call of the tool.
        /// </summary>
        /// <param name="call">The call.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public override Task<string> ExecuteAsync(ToolCall call, CancellationToken cancellationToken = default)
        {
            var result = new DateTimeResult(DateTimeOffset.Now, TimeZoneInfo.Local);
            return Task.FromResult(SuccessResult(result));
        }


        /// <summary>
        /// DateTimeResult structure.
        /// </summary>
        private sealed record DateTimeResult
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="DateTimeResult"/> class.
            /// </summary>
            /// <param name="localTime">The local time.</param>
            /// <param name="timeZone">The time zone.</param>
            public DateTimeResult(DateTimeOffset localTime, TimeZoneInfo timeZone)
            {
                Date = localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                Day = localTime.ToString("dddd", CultureInfo.InvariantCulture);
                Time = localTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                TimeZone = timeZone.IsDaylightSavingTime(localTime) ? timeZone.DaylightName : timeZone.StandardName;
                UtcOffset = localTime.ToString("zzz", CultureInfo.InvariantCulture);
                Utc = localTime.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            }

            public string Date { get; }
            public string Day { get; }
            public string Time { get; }
            public string TimeZone { get; }
            public string UtcOffset { get; }
            public string Utc { get; }
        }
    }
}
