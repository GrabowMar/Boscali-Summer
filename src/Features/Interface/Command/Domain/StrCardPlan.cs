using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal enum StrCardAct : byte { None, Pick, Accept }

    internal struct StrCardButton
    {
        public string Label;
        public StrCardAct Act;

        public StrItemId Target;
        public StrAct Gate;
    }

    internal sealed class StrCardPlan
    {
        public const int MaxLines = 4;

        public bool Valid;
        public StrItemId Id;
        public string Tag = "", Chip = "", Title = "";
        public StrInkRole Ink;
        public readonly string[] Lines = new string[MaxLines];
        public int LineCount;
        public StrCardButton Primary, Secondary;
        public string Reason = "";

        public static void Build(StrCardPlan into, StrViewModel vm, StrItemId id)
        {
            if (into == null) return;
            into.Valid = false; into.Id = StrItemId.None;
            into.Tag = into.Chip = into.Title = into.Reason = "";
            into.LineCount = 0; into.Primary = default; into.Secondary = default;
            if (vm == null || id.IsNone) return;
            switch (id.Kind)
            {
                case StrItemKind.Effort: into.Effort(vm, id); break;
                case StrItemKind.Proposal: into.Proposal(vm, id); break;
                case StrItemKind.Front: into.Front(vm, id); break;
                case StrItemKind.Sortie: into.Sortie(vm, id); break;
                case StrItemKind.Post: into.Post(vm, id); break;
            }
            if (!into.Valid) return;
            into.Id = id;
            if (into.Primary.Act != StrCardAct.None && !into.Primary.Gate.Allowed) into.Reason = into.Primary.Gate.Text;
            else if (into.Secondary.Act != StrCardAct.None && !into.Secondary.Gate.Allowed) into.Reason = into.Secondary.Gate.Text;
        }

        private void Effort(StrViewModel vm, StrItemId id)
        {
            StrEffortView e = vm.Effort;
            if (!e.Live || e.Id != id) return;
            Start(e.Tag, e.KindText, e.Name, StrInkRole.Effort);
            Line(TheaterWords.Kind(e.Kind), e.PhaseText, e.PickedText);
            Line(e.VehiclesText, e.GroupsText);
            Line(e.MovementText);
            if (e.LockSeconds > 0) Line("LOCK", e.LockText);
        }

        private void Proposal(StrViewModel vm, StrItemId id)
        {
            StrProposalRow p = StrGate.Proposal(vm, id);
            if (p == null) return;
            Start(p.Tag, p.KindText, p.Name, StrInkRole.Effort);
            Line(p.Aim);
            Line("RISK " + p.RiskText, p.WaveText);
            if (vm.Wave.Present) Line(vm.Wave.PoolText);
            Primary = PickButton(vm, p);
        }

        private void Front(StrViewModel vm, StrItemId id)
        {
            StrFrontRow f = null;
            for (int i = 0; i < vm.FrontCount && i < vm.Fronts.Length; i++)
                if (vm.Fronts[i] != null && vm.Fronts[i].Id == id) { f = vm.Fronts[i]; break; }
            if (f == null) return;
            Start(f.Tag, "", f.Name, f.Ink);

            Line(f.StatusText, "HOSTILE " + f.PressureText, f.TrendText);

            StrProposalRow offer = f.Offer.IsNone ? null : StrGate.Proposal(vm, f.Offer);
            if (offer == null) return;
            Line("OFFER " + f.OfferText);
            Primary = PickButton(vm, offer);
        }

        private void Sortie(StrViewModel vm, StrItemId id)
        {
            StrSortieRow s = StrGate.Sortie(vm, id);
            if (s == null) return;
            Start(s.Tag, s.ChipText, s.Title, s.Offered ? StrInkRole.Offered : StrInkRole.Effort);
            Line(s.DistanceText, s.RewardText, s.TimeText);
            Line(s.StateText, s.ByText);
            if (s.Offered) Primary = new StrCardButton { Label = "ACCEPT", Act = StrCardAct.Accept, Target = id, Gate = s.Accept };
        }

        private void Post(StrViewModel vm, StrItemId id)
        {
            StrPostRow p = null;
            for (int i = 0; i < vm.PostCount && i < vm.Posts.Length; i++)
                if (vm.Posts[i] != null && vm.Posts[i].Id == id) { p = vm.Posts[i]; break; }
            if (p == null) return;
            StrSortieRow ticket = p.Ticket.IsNone ? null : StrGate.Sortie(vm, p.Ticket);
            Start("", ticket != null ? "STRIKE" : "COMMAND POST", p.Name, StrInkRole.Strike);
            Line(p.Role, p.Site);
            Line(p.BountyText, p.Capped ? "CAPPED" : "");
            Line(p.TraitText);
            Line(p.SeenText);
            if (ticket != null && ticket.Offered)
                Primary = new StrCardButton { Label = "ACCEPT STRIKE", Act = StrCardAct.Accept, Target = ticket.Id, Gate = ticket.Accept };
        }

        private static StrCardButton PickButton(StrViewModel vm, StrProposalRow p) =>
            new StrCardButton { Label = vm.Effort.Live ? "REDIRECT HERE" : "MAKE MAIN EFFORT", Act = StrCardAct.Pick, Target = p.Id, Gate = p.Pick };

        private void Start(string tag, string chip, string title, StrInkRole ink)
        {
            Valid = true;
            Tag = tag ?? ""; Chip = chip ?? ""; Title = title ?? ""; Ink = ink;
        }

        private void Line(string a, string b = "", string c = "")
        {
            if (LineCount >= MaxLines) return;
            bool ha = !string.IsNullOrEmpty(a), hb = !string.IsNullOrEmpty(b), hc = !string.IsNullOrEmpty(c);
            if (!ha && !hb && !hc) return;
            string line = ha ? a : "";
            if (hb) line = line.Length > 0 ? line + StrWords.Dot + b : b;
            if (hc) line = line.Length > 0 ? line + StrWords.Dot + c : c;
            Lines[LineCount++] = line;
        }
    }
}
