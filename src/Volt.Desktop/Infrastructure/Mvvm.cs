using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Volt.Core.Localization;

namespace Volt.Desktop.Infrastructure;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    public override string ToString() => SpokenName.Of(this);

    /// <summary>Raises change notifications for every property, e.g. after the language changed.</summary>
    protected void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute()) { }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => execute(parameter);
}

/// <summary>
/// Localised strings for XAML: <c>{Binding [nav.overview], Source={x:Static infra:Loc.Instance}}</c>.
/// Changing the language refreshes every binding at once.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private Localizer _localizer = new(Localizer.DetectLanguage());

    public Localizer Localizer => _localizer;
    public string Language => _localizer.Language;
    public string this[string key] => _localizer[key];

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    public void SetLanguage(string language)
    {
        if (language == _localizer.Language) { UpdateResources(); return; }
        _localizer = new Localizer(language);
        UpdateResources();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke();
    }

    /// <summary>Texts used inside control templates (switch labels) as application resources.</summary>
    private void UpdateResources()
    {
        if (System.Windows.Application.Current is not { } app) return;
        app.Resources["SwitchOn"] = _localizer["common.on"];
        app.Resources["SwitchOff"] = _localizer["common.off"];
    }

    public static string T(string key) => Instance._localizer[key];
    public static string F(string key, params object?[] args) => Instance._localizer.Format(key, args);
    /// <summary>A unit, and the units in a finished piece of text, in the language of Volt. For the eye only, see <see cref="ValueFormatter.Unit"/>.</summary>
    public static string Unit(string unit) => ValueFormatter.Unit(unit, Instance._localizer.Culture);
    public static string Said(string text) => ValueFormatter.Said(text, Instance._localizer.Culture);
}

public static class ListExtensions
{
    public static int FindIndex<T>(this IReadOnlyList<T> list, Func<T, bool> match)
    {
        for (int i = 0; i < list.Count; i++)
            if (match(list[i])) return i;
        return -1;
    }
}

/// <summary>Confirmation dialogs. Setting VOLT_AUTOCONFIRM=1 answers "OK" automatically (only for UI automation tests).</summary>
public static class Confirm
{
    public static bool Ask(string text, System.Windows.MessageBoxImage icon = System.Windows.MessageBoxImage.Question) =>
        Environment.GetEnvironmentVariable("VOLT_AUTOCONFIRM") == "1" ||
        System.Windows.MessageBox.Show(text, "Volt", System.Windows.MessageBoxButton.OKCancel, icon, System.Windows.MessageBoxResult.Cancel) == System.Windows.MessageBoxResult.OK;
}

/// <summary>Save-file dialog. VOLT_SAVE_PATH=file skips the dialog and uses that path (only for UI automation tests).</summary>
public static class SaveDialog
{
    public static string? Ask(string filter, string fileName)
    {
        if (Environment.GetEnvironmentVariable("VOLT_SAVE_PATH") is { Length: > 0 } path) return path;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = fileName };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
