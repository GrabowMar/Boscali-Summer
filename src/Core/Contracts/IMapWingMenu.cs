using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IMapWingMenu
    {
        void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions);

        bool TakesRightClick { get; }
    }

    internal struct MapMenuRow { internal string Key, Value; internal Color Tone; }

    internal struct MapMenuAction { internal string Label, Group; internal AvIcon Icon; internal Action Invoke; internal bool Half; }
}
