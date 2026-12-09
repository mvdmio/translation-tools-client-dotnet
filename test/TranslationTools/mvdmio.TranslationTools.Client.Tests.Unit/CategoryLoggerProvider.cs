using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace mvdmio.TranslationTools.Client.Tests.Unit;

internal sealed class CategoryLoggerProvider : ILoggerProvider
{
   public ConcurrentQueue<CategorizedLogEntry> Entries { get; } = new();

   public ILogger CreateLogger(string categoryName)
   {
      return new CategoryLogger(categoryName, Entries);
   }

   public void Dispose()
   {
   }

   private sealed class CategoryLogger(string category, ConcurrentQueue<CategorizedLogEntry> entries) : ILogger
   {
      public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

      public bool IsEnabled(LogLevel logLevel) => true;

      public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
      {
         entries.Enqueue(new CategorizedLogEntry(category, logLevel, formatter(state, exception), exception));
      }
   }
}

internal sealed record CategorizedLogEntry(string Category, LogLevel Level, string Message, Exception? Exception);
