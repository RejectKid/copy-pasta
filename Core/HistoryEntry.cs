namespace CopyPasta;

internal sealed class HistoryEntry
{
    public string Text { get; set; } = string.Empty;
    public TextStyleSnapshot? Style { get; set; }
    public Guid? ImageId { get; init; }
    public string? ImageName { get; init; }
    public string? ImageExtension { get; init; }
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.Now;

    public bool IsImage => ImageId.HasValue;
    public bool HasContent => IsImage || !string.IsNullOrEmpty(Text);
    public bool HasStyle => Style is { HasAny: true };

    public string SummaryText
    {
        get
        {
            var singleLine = (IsImage ? ImageName ?? "Image" : Text)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal)
                .Replace("\t", " ", StringComparison.Ordinal)
                .Trim();

            if (singleLine.Length == 0)
            {
                singleLine = "(whitespace)";
            }

            if (singleLine.Length > 76)
            {
                singleLine = singleLine[..73] + "...";
            }

            return singleLine;
        }
    }

    public string DisplayText => $"{CapturedAt.LocalDateTime:g}  {(HasStyle ? "[Rich text] " : string.Empty)}{SummaryText}";

    public override string ToString() => DisplayText;
}
