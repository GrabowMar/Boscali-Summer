namespace BoscaliSummer.Core.Contracts
{
    internal interface IWeatherDirector
    {
        bool Hold(string setPiece);

        void Resume();

        void OpenConsole();
    }
}
