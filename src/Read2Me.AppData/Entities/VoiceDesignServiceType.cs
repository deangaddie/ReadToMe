namespace Read2Me.AppData.Entities
{
    /// <summary>Selects the voice-design backend and its settings shape.</summary>
    public enum VoiceDesignServiceType
    {
        // 0–2 are reserved, never reuse: VoxCpm2 and Qwen3 (removed by ADR 0021), and Chatterbox, which never had a design mode.
        Breeze = 3,
    }
}
