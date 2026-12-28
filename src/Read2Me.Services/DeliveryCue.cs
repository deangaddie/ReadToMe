namespace Read2Me.Services;

/// <summary>
/// What a <b>Delivery cue</b> is as text, whoever writes it: a user, an import or a model. What a hand
/// edit does to an item's protection is not here (<see cref="Mutations.Implementations.HandCue"/>).
/// </summary>
internal static class DeliveryCue
{
    /// <summary>
    /// The longest cue a model may answer. A longer one drifts from how the line sounds into what it is
    /// about.
    /// </summary>
    public const int MaxAnswerLength = 40;

    /// <summary>What a model answers for a neutral line.</summary>
    private const string Plain = "plain";

    /// <summary>Trimmed; blank is null, no cue.</summary>
    public static string? Normalise(string? cue) => string.IsNullOrWhiteSpace(cue) ? null : cue.Trim();

    /// <summary>A model's cue as it is stored: "plain", in any case, is no cue either.</summary>
    public static string? FromAnswer(string? answer) =>
        Normalise(answer) is { } cue && !cue.Equals(Plain, StringComparison.OrdinalIgnoreCase) ? cue : null;
}
