using System.Collections.Concurrent;
using System.Reflection;

namespace Volt.Desktop.Infrastructure;

/// <summary>A row of a list that is a record: its own <c>ToString</c> would read out every property with its name.</summary>
public abstract record SpokenRecord { public sealed override string ToString() => SpokenName.Of(this); }

/// <summary>A row of a list that never changes. Rows that do are <see cref="ObservableObject"/>.</summary>
public abstract class SpokenItem { public override string ToString() => SpokenName.Of(this); }

/// <summary>What a screen reader calls a row. Without it WPF reads out the name of the class: "Volt.Desktop.ViewModels.OverviewCard".</summary>
internal static class SpokenName
{
    private static readonly string[] Names = ["Spoken", "AccessibleName", "Title", "Name", "Label", "Text", "What", "Time", "Device", "Driver", "Cpu", "Kind"];
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> Known = new();

    private static PropertyInfo? Find(Type row) => Known.GetOrAdd(row, type => Names.Select(n => type.GetProperty(n)).FirstOrDefault(p => p is { CanRead: true } && p.PropertyType == typeof(string)));
    internal static bool Has(Type row) => Find(row) is not null;
    public static string Of(object row) => Find(row.GetType())?.GetValue(row) as string ?? "";
}
