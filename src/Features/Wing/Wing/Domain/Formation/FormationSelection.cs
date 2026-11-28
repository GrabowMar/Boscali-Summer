using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal enum SpacingPreset : byte { Close, Standard, Open, Spread }

    internal sealed class FormationSelection
    {
        private readonly List<FormationDefinition> all;

        public FormationDefinition Current { get; private set; }
        public SpacingPreset Spacing = SpacingPreset.Standard;
        public FormationUse Use { get; private set; } = FormationUse.Jet;

        private readonly FormationDefinition[] lastByUse = new FormationDefinition[3];

        public FormationSelection(List<FormationDefinition> catalog, string defaultId)
        {
            all = catalog;
            Current = FormationCatalog.Find(all, defaultId) ?? all[0];
        }

        public float SpacingMetres => Current.ClampSpacing(Metres(Spacing));

        public static float Metres(SpacingPreset p)
        {
            switch (p)
            {
                case SpacingPreset.Close: return FormationCatalog.Close;
                case SpacingPreset.Open: return FormationCatalog.Open;
                case SpacingPreset.Spread: return FormationCatalog.Spread;
                default: return FormationCatalog.Standard;
            }
        }

        public bool Select(string id)
        {
            FormationDefinition d = FormationCatalog.Find(all, id);
            if (d == null) return false;
            Current = d;
            return true;
        }

        public static string EscortDefaultId(bool anyRotary) => anyRotary ? "close-escort" : "high-cover";

        public void SetUse(FormationUse use, string defaultId)
        {
            if (use == Use) return;
            lastByUse[Slot(Use)] = Current;
            Use = use;
            FormationDefinition remembered = lastByUse[Slot(use)];
            if (remembered != null && Suits(remembered))
            {
                Current = remembered;
                return;
            }
            if (Suits(Current)) return;
            FormationDefinition d = FormationCatalog.Find(all, defaultId);
            Current = d != null && Suits(d) ? d : all.Find(Suits) ?? Current;
        }

        private static int Slot(FormationUse use) => use == FormationUse.Rotary ? 1 : use == FormationUse.Escort ? 2 : 0;

        private bool Suits(FormationDefinition d) => (d.Use & Use) != 0;

        public FormationDefinition NextShape() => Step(sameFamily: true);

        public FormationDefinition NextFamily() => Step(sameFamily: false);

        public void Suitable(List<FormationDefinition> into)
        {
            into.Clear();
            foreach (FormationDefinition d in all)
                if (Suits(d)) into.Add(d);
        }

        public static void Families(List<FormationDefinition> shapes, List<string> into)
        {
            into.Clear();
            foreach (FormationDefinition d in shapes)
                if (!into.Contains(d.Family)) into.Add(d.Family);
        }

        private FormationDefinition Step(bool sameFamily)
        {
            int i = all.IndexOf(Current);
            for (int k = 1; k <= all.Count; k++)
            {
                FormationDefinition d = all[(i + k) % all.Count];
                if (Suits(d) && (d.Family == Current.Family) == sameFamily)
                {
                    Current = d;
                    break;
                }
            }
            return Current;
        }
    }
}
