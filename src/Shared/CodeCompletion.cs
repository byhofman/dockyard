namespace Dockyard.Shared;

// What Ctrl+Space offers: shown as Text with its Description, and Insert put where the caret is.
sealed record CodeCompletion(string Text, string Description, string Insert);
