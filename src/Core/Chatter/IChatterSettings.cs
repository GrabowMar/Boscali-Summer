namespace BoscaliSummer.Core.Chatter
{
    internal interface IChatterSettings
    {
        ChatterLevel Radio { get; }

        string VoicePacks { get; }

        string PackConditions { get; }

        float VoicePackVolume { get; }

        string DataRoot { get; }

        bool AnswerDown(bool yes);

        string AnswerKey(bool yes);
    }
}
