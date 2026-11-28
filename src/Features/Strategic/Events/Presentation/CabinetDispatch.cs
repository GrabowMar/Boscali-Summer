using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Events.Presentation
{
    internal sealed class CabinetDispatch : IPoliticalDispatch
    {
        public CabinetCard Card { get; private set; }
        private Action<int> pick;

        public void Show(CabinetCard card, Action<int> onPick)
        {
            Card = card;
            pick = onPick;
        }

        public void Close(int serial)
        {
            if (Card != null && Card.Serial == serial) { Card = null; pick = null; }
        }

        public void Choose(int option)
        {
            if (Card != null && Card.Chosen < 0) pick?.Invoke(option);
        }

        public bool Waiting => Card != null && Card.Chosen < 0;
    }
}
