namespace Read2Me.Services.Audio.ParagraphTts
{
    /// <summary>
    /// The voice has no transcript of its reference audio, and the model can't clone without one.
    /// Thrown before anything is sent: the user has to add it, and the service is fine, so it is
    /// never reported to the watchdog. The message is shown to the user as it is.
    /// </summary>
    public sealed class MissingReferenceTranscriptException() : Exception(
        "This voice has no transcript, and Breeze needs one to clone it. On the Cast page, add what its " +
        "reference audio says under Transcript, then try again.");
}
