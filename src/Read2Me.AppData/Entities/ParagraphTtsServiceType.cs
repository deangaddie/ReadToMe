namespace Read2Me.AppData.Entities
{
    /// <summary>Selects the paragraph-TTS backend and its settings shape.</summary>
    public enum ParagraphTtsServiceType
    {
        // 0–3 are reserved, never reuse: VoxCpm2, Chatterbox, ChatterboxTurbo and Qwen3Base (removed by ADR 0010 and ADR 0021).
        /// <summary>Breeze TTS 2 voice cloning on the audio.cpp runtime; follows per-item VoiceInstructions.</summary>
        Breeze = 4,
    }
}
