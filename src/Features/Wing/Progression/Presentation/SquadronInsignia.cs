using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Progression.Configuration;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression.Presentation
{
    internal sealed class SquadronInsignia : ISquadronInsignia
    {
        private readonly ProgressionSettings settings;
        private readonly EmblemCanvas canvas = new EmblemCanvas();
        private string file, text;
        private Sprite fileSprite;
        private EmblemDesign design = EmblemDesign.Default;

        public SquadronInsignia(ProgressionSettings settings) => this.settings = settings;

        public Sprite Current
        {
            get
            {
                string path = settings.EmblemFile.Value;
                if (!string.Equals(path, file))
                {
                    file = path;
                    fileSprite = EmblemRenderer.File(path);
                }
                if (fileSprite != null) return fileSprite;
                string wanted = settings.Emblem.Value;
                if (!string.Equals(wanted, text))
                {
                    text = wanted;
                    design = EmblemDesign.Parse(wanted, EmblemDesign.Default);
                }
                return canvas.Draw(design);
            }
        }
    }
}
