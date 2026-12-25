namespace Volt.Core.Diagnostics;

/// <summary>
/// NVMe drives tell at which temperature they call themselves hot; that is anything from 69 to 85 °C. One limit for all would
/// raise false alarms for some and come too late for others.
/// </summary>
public static class DriveHeat
{
    /// <summary>Name of the sensor that holds the drive's own limit. It is no temperature of the drive.</summary>
    public const string LimitSensor = "Warning Temperature";

    /// <summary>For drives that tell nothing: many hard disks are made for 60 °C at most.</summary>
    public const double Usual = 60;

    /// <summary>The limit when it is believable, otherwise NaN. Some drives answer with zero or nonsense.</summary>
    public static double Limit(double told) => told is >= 50 and <= 110 ? told : double.NaN;

    public static bool IsLimit(string sensor) => sensor.StartsWith("Warning", StringComparison.OrdinalIgnoreCase) || sensor.StartsWith("Critical", StringComparison.OrdinalIgnoreCase);
}
