using System.Globalization;
using System.Reflection;

namespace StockCombinationsGenerator.Web;

/// <summary>
/// Small helper for showing build metadata in the UI.
/// </summary>
public static class AppBuildInfo
{
    private static readonly Assembly Assembly = typeof(AppBuildInfo).Assembly;

    public static string BuildDate
    {
        get
        {
            string? rawValue = Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attribute => string.Equals(attribute.Key, "BuildDateUtc", StringComparison.OrdinalIgnoreCase))
                ?.Value?.Replace(" UTC", "");

            if (DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTime parsedDate))
                return parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            return "Unknown";
        }
    }
}
