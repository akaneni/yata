using System;
using System.Diagnostics;

namespace Yata.Helpers;

/// <summary>
/// Development-only test configuration and diagnostic logging.
/// Compiled out in Release builds so it can never activate in production.
/// </summary>
internal static class DevTestConfig
{
  public static bool IsEnabled
  {
    get
    {
#if DEBUG
      return string.Equals(
          Environment.GetEnvironmentVariable("YATA_DEV_TEST"),
          "1",
          StringComparison.OrdinalIgnoreCase);
#else
            return false;
#endif
    }
  }

  public static bool MockWeather
  {
    get
    {
#if DEBUG
      return IsEnabled && string.Equals(
          Environment.GetEnvironmentVariable("YATA_DEV_MOCK_WEATHER"),
          "1",
          StringComparison.OrdinalIgnoreCase);
#else
            return false;
#endif
    }
  }

  public static TimeSpan WaterPollInterval => IsEnabled ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1);
  public static TimeSpan WaterReminderInterval(int productionMinutes) =>
      IsEnabled ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(productionMinutes);

  public static TimeSpan WeatherPollInterval => IsEnabled ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(1);
  public static TimeSpan WeatherRefreshInterval => IsEnabled ? TimeSpan.FromSeconds(60) : TimeSpan.FromMinutes(30);

  [Conditional("DEBUG")]
  public static void Trace(string area, string message)
  {
    Debug.WriteLine($"[Yata:{area}] {DateTime.Now:HH:mm:ss.fff} {message}");
    if (IsEnabled)
      Log.Info($"dev:{area}", message);
  }
}