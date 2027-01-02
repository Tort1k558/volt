using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record TroubleAction(string Title, RelayCommand Run, bool Main) : SpokenRecord;

/// <summary>A measured value, large, with its name below.</summary>
/// <param name="High">Worth a look: drawn in the colour of warnings.</param>
public sealed record AnswerFigure(string Value, string Name, bool High = false) : SpokenRecord
{
    public string Spoken => $"{Name}: {Value}";
    public string BrushKey => High ? "WarningBrush" : "TextBrush";
}

/// <summary>
/// One form for every answer to "What happened?": the cause, one step, what was measured, and the rest for whoever wants it.
/// Words of doubt belong to the cause or the step. Behind "More" nobody reads them, and the answer would look certain.
/// </summary>
/// <param name="Title">The cause.</param>
/// <param name="Step">What to do next, in one or two sentences.</param>
public sealed record Answer(string Title, string Step) : SpokenRecord
{
    public static readonly Answer None = new("", "");

    /// <summary>Keeps somebody from harm, so it is never hidden.</summary>
    public string Caution { get; init; } = "";
    /// <summary>Whether the PC may be used in the meantime; "" where nobody would ask.</summary>
    public string GoOn { get; init; } = "";
    public bool GoOnFine { get; init; }
    public string GoOnGlyph => GoOnFine ? "\uE73E" : "\uE7BA";
    public string GoOnBrush => GoOnFine ? "OkBrush" : "WarningBrush";
    public IReadOnlyList<AnswerFigure> Figures { get; init; } = [];
    /// <summary>From when the figures are, if that is not this moment.</summary>
    public string FiguresFrom { get; init; } = "";
    public IReadOnlyList<string> More { get; init; } = [];
    /// <summary>Other causes that were found and are listed behind "More".</summary>
    public int Also { get; init; }
    public IReadOnlyList<TroubleAction> Actions { get; init; } = [];
    /// <summary>Buttons for what is told behind "More".</summary>
    public IReadOnlyList<TroubleAction> MoreActions { get; init; } = [];
    /// <summary>Not an answer yet: so many seconds are measured.</summary>
    public int Seconds { get; init; }

    public bool Measuring => Seconds > 0;
    public TroubleAction? Main => Actions.FirstOrDefault(a => a.Main);
    public IReadOnlyList<TroubleAction> Others => [.. Actions.Where(a => !a.Main)];
    public string MoreText => string.Join("\n\n", More.Where(m => m.Length > 0));
    public bool HasMore => MoreText.Length > 0 || MoreActions.Count > 0;
    public string MoreTitle => Also > 0 ? Loc.F("trouble.more.also", Also) : Loc.T("trouble.more");
    /// <summary>What a screen reader says by itself when the answer appears: the cause, then the step.</summary>
    public string Spoken => string.Join(" ", new[] { Title.TrimEnd('.', '…') + ".", Step, Caution, GoOn }.Where(s => s.Length > 1));
    /// <summary>Everything in one text.</summary>
    public string Text => string.Join("\n", new[] { Step, Caution, GoOn, string.Join(" · ", Figures.Select(f => f.Spoken)), MoreText }.Where(s => s.Length > 0));
}
