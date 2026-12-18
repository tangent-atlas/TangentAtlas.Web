// <copyright file="LogCapture.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

/// <summary>
/// What a test site logs, kept in memory instead of written to the console: a passing run prints nothing, and a test that
/// provokes a warning or an error asserts on the entries it expects.
/// </summary>
/// <remarks>
/// The capture is the site's only logging provider.  That also keeps Windows' event log out of the tests: IdentityModel
/// keeps the first site's logger in a static, so a test that validated a token after that site had shut down wrote to its
/// disposed event log and failed ("Cannot access a disposed object. Object name: 'EventLogInternal'").
/// </remarks>
public sealed class LogCapture : ILoggerProvider
{
    private readonly ConcurrentQueue<Entry> entries = new();

    /// <summary>Gets every entry so far, in the order they were logged.</summary>
    public IReadOnlyList<Entry> Entries => this.entries.ToArray();

    /// <summary>Gets the entries at Warning and above.</summary>
    public IReadOnlyList<Entry> Problems => this.entries.Where(entry => entry.Level >= LogLevel.Warning).ToArray();

    /// <summary>
    /// Gets the entries logged after the first <paramref name="count"/>: what one test caused, on a site its class shares.
    /// </summary>
    /// <param name="count">How many entries there were before (<c>Entries.Count</c>, read when the test began).</param>
    /// <returns>The entries since.</returns>
    public IReadOnlyList<Entry> Since(int count) => this.entries.Skip(count).ToArray();

    /// <summary>
    /// Makes this capture the site's only logging provider, taking entries from Information up whatever the settings say.
    /// </summary>
    /// <param name="logging">The site's logging.</param>
    public void ReplaceProviders(ILoggingBuilder logging)
    {
        logging.ClearProviders();
        logging.AddProvider(this);
        logging.AddFilter<LogCapture>(null, LogLevel.Information);
    }

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    /// <inheritdoc/>
    public void Dispose() => GC.SuppressFinalize(this);

    /// <summary>One entry: who logged it, how severe it is, and what it said.</summary>
    public sealed class Entry
    {
        internal Entry(string category, LogLevel level, EventId eventId, string message, Exception? exception)
        {
            this.Category = category;
            this.Level = level;
            this.EventId = eventId;
            this.Message = message;
            this.Exception = exception;
        }

        /// <summary>Gets the logger's category (its class's full name, usually).</summary>
        public string Category { get; }

        /// <summary>Gets the entry's level.</summary>
        public LogLevel Level { get; }

        /// <summary>Gets the entry's event ID.</summary>
        public EventId EventId { get; }

        /// <summary>Gets the formatted message.</summary>
        public string Message { get; }

        /// <summary>Gets the exception logged with the entry, if any.</summary>
        public Exception? Exception { get; }

        /// <inheritdoc/>
        public override string ToString() => $"{this.Level} {this.Category}: {this.Message}{(this.Exception is null ? string.Empty : $" ({this.Exception.GetType().Name}: {this.Exception.Message})")}";
    }

    private sealed class Logger(LogCapture capture, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            capture.entries.Enqueue(new Entry(category, logLevel, eventId, formatter(state, exception), exception));
        }
    }
}
