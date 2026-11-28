using System;
using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IKaijuBoss
    {
        string Summon();

        string CannotSummon();

        string Dismiss();

        GameObject Body { get; }

        bool Dead { get; }

        int Generation { get; }

        event Action Defeated;
    }
}
