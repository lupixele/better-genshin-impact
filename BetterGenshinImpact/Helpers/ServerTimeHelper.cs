using System;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Provides the current time in the configured server time zone
/// </summary>
public interface IServerTimeProvider
{
    /// <summary>
    /// Gets the current time adjusted to the server's time zone offset
    /// </summary>
    /// <returns> represents the current server time <see cref="DateTimeOffset"/></returns>
    DateTimeOffset GetServerTimeNow();
    
    /// <summary>
    /// Get server time zone offset
    /// </summary>
    /// <returns> represents the server time zone offset of <see cref="TimeSpan"/></returns>
    TimeSpan GetServerTimeOffset();
}

/// <inheritdoc cref="IServerTimeProvider"/>
/// <remarks>
/// This implementation uses <see cref="TimeProvider"/> to get the current UTC time,
/// Then apply the configured server time zone offset
/// </remarks>
public class ServerTimeProvider : IServerTimeProvider
{
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Injected configuration root for reading server time zone offsets
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Initialize a new instance of class <see cref="ServerTimeProvider"/>
    /// </summary>
    /// <param name="timeProvider"> used to obtain the base UTC time <see cref="TimeProvider"/></param>
    /// <param name="config">Injected configuration root </param>
    public ServerTimeProvider(TimeProvider timeProvider, AllConfig config)
    {
        _timeProvider = timeProvider;
        _config = config;
    }

    /// <inheritdoc/>
    public DateTimeOffset GetServerTimeNow()
    {
        var serverOffset = GetServerTimeOffset();
        return _timeProvider.GetUtcNow().ToOffset(serverOffset);
    }

    public TimeSpan GetServerTimeOffset()
    {
        try
        {
            return _config.OtherConfig.ServerTimeZoneOffset;
        }
        // Fallback when reading configuration fails
        catch (Exception)
        {
            // If the configuration is not loaded, Beijing time is assumed for core developer testing
            return TimeSpan.FromHours(8);
        }
    }
}

/// <summary>
/// Provides a static look and feel for easy access to server times
/// </summary>
public static class ServerTimeHelper
{
    private static IServerTimeProvider? _serverTimeProvider;

    /// <summary>
    /// Use a concrete <see cref="IServerTimeProvider"/> implementation to initialize the static helper class
    /// This method must be called once during application startup
    /// </summary>
    /// <param name="serverTimeProvider"> Provider for retrieving server time </param>
    /// <exception cref="ArgumentNullException">Throws </exception> when <paramref name="serverTimeProvider"/> is null
    public static void Initialize(IServerTimeProvider serverTimeProvider)
    {
        _serverTimeProvider = serverTimeProvider ?? throw new ArgumentNullException(nameof(serverTimeProvider));
    }

    /// <summary>
    /// Gets the current time adjusted to the server's time zone offset
    /// </summary>
    /// <returns> represents the current server time <see cref="DateTimeOffset"/></returns>
    /// <exception cref="InvalidOperationException">
    /// Throws if <see cref="Initialize"/> has not been called yet
    /// </exception>
    public static DateTimeOffset GetServerTimeNow()
    {
        if (_serverTimeProvider is null)
        {
            throw new InvalidOperationException(
                $"{nameof(ServerTimeHelper)} Not initialized yet. Please call {nameof(Initialize)} first.");
        }

        return _serverTimeProvider.GetServerTimeNow();
    }
    
    /// <summary>
    /// Get server time zone offset
    /// </summary>
    /// <returns> represents the server time zone offset of <see cref="TimeSpan"/></returns>
    /// <exception cref="InvalidOperationException">
    /// Throws if <see cref="Initialize"/> has not been called yet
    /// </exception>
    public static TimeSpan GetServerTimeOffset()
    {
        if (_serverTimeProvider is null)
        {
            throw new InvalidOperationException(
                $"{nameof(ServerTimeHelper)} Not initialized yet. Please call {nameof(Initialize)} first.");
        }

        return _serverTimeProvider.GetServerTimeOffset();
    }
}