using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IKneeboardGallery
    {
        int Count { get; }

        int Selected { get; set; }
        string Name(int index);

        Texture2D Card(int index);
        Sprite Preview(int index);
    }
}
