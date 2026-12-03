namespace Dockyard.Dashboard.Common;

sealed class DialogField : Observable
{
    string text;
    string? choice;
    bool isChecked;

    public DialogField(string label, string text = "", string placeholder = "", IReadOnlyList<string>? choices = null)
    {
        Label = label;
        this.text = text;
        Placeholder = placeholder;
        Choices = choices;
        choice = choices?.FirstOrDefault();
    }

    DialogField(string label, bool isChecked) : this(label)
    {
        IsCheck = true;
        this.isChecked = isChecked;
    }

    public static DialogField Check(string label, bool isChecked = false) => new(label, isChecked);

    // Typed without being shown, as a password.
    public static DialogField Secret(string label, string placeholder = "") => new(label, "", placeholder) { IsSecret = true };

    // A YAML or JSON text in the code editor; problem says what is wrong with it as it is typed.
    public static DialogField Code(string label, string text, Shared.CodeLanguage language, Func<string, string?>? problem = null,
        string? actionText = null, Command? action = null) =>
        new(label, text) { IsCode = true, Language = language, problemOf = problem, ActionText = actionText, ActionCommand = action };

    Func<string, string?>? problemOf;
    Func<string, string?>? warningOf;
    bool isShown = true;

    public Func<string, string?>? Validate { init => problemOf = value; }
    public Func<string, string?>? Warn { init => warningOf = value; }
    public string? Warning => warningOf?.Invoke(text);
    public bool HasWarning => Warning is not null && !HasProblem;

    public bool IsShown { get => isShown; set => Set(ref isShown, value); }

    // A link beside the label that does something with this field, such as opening its text elsewhere.
    public string? ActionText { get; init; }
    public Command? ActionCommand { get; init; }
    public bool HasAction => ActionCommand is not null;

    string? note;
    public string? Note { get => note; set { if (Set(ref note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => note is not null;

    public string Label { get; }
    public string Placeholder { get; }
    public IReadOnlyList<string>? Choices { get; }
    public bool IsCheck { get; }
    public bool IsCode { get; private init; }
    public bool IsSecret { get; private init; }
    public Shared.CodeLanguage Language { get; private init; }
    public bool IsChoice => Choices is not null;
    public bool IsText => Choices is null && !IsCheck && !IsCode && !IsSecret;
    public string? Problem => problemOf?.Invoke(text);
    public bool HasProblem => Problem is not null;
    public bool HasLabel => !IsCheck;
    public event Action? Changed;

    public bool IsChecked
    {
        get => isChecked;
        set { if (Set(ref isChecked, value)) Changed?.Invoke(); }
    }

    public string Text
    {
        get => text;
        set
        {
            if (!Set(ref text, value ?? "")) return;
            Raise(nameof(Problem), nameof(HasProblem), nameof(Warning), nameof(HasWarning));
            Changed?.Invoke();
        }
    }

    public string? Choice
    {
        get => choice;
        set { if (Set(ref choice, value)) Changed?.Invoke(); }
    }

    public string Value => IsChoice ? Choice ?? "" : Text.Trim();
}
