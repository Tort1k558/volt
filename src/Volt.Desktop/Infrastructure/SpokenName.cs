using System.Collections.Concurrent;
using System.Reflection;

namespace Volt.Desktop.Infrastructure;

/// <summary>What a screen reader calls a row. Without it WPF reads out the name of the class: "Volt.Desktop.ViewModels.OverviewCard".</summary>
internal static class SpokenName
{
    private static readonly string[] Names = ["Spoken", "AccessibleName", "Title", "Name", "Label", "Text", "Caption"];
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> Known = new();

    public static string Of(object row)
    {
        var property = Known.GetOrAdd(row.GetType(), type => Names.Select(n => type.GetProperty(n)).FirstOrDefault(p => p is { CanRead: true } && p.PropertyType == typeof(string)));
        return property?.GetValue(row) as string ?? "";
    }
}
