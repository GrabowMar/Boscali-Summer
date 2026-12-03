using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal struct ScopeTarget
    {
        public int Element, From;
        public bool Everyone, Detached;
        public string Reason;
    }

    internal sealed class ElementRoster
    {
        public const int MaxElements = WingScope.MaxElements, MaxName = 12;
        private readonly Dictionary<uint, int> elements = new Dictionary<uint, int>();
        private readonly List<uint> members = new List<uint>();
        private readonly int[] counts = new int[MaxElements];
        private readonly string[] names = new string[MaxElements];
        private readonly List<uint> selection = new List<uint>();
        private readonly List<int> formerElements = new List<int>();
        private readonly string[] formerNames = new string[MaxElements];

        public static string Letter(int element) => ((char)('A' + element)).ToString();
        public int Count(int element) => element >= 0 && element < MaxElements ? counts[element] : 0;
        public bool InUse(int element) => element == 0 || Count(element) != 0;
        public string Name(int element) => names[element] ?? Letter(element);
        public int ElementOf(uint id) => elements.TryGetValue(id, out int element) ? element : 0;

        public void Add(uint id)
        {
            if (elements.ContainsKey(id)) return;
            members.Add(id);
            elements.Add(id, 0);
            counts[0]++;
        }

        public void Remove(uint id)
        {
            if (!elements.TryGetValue(id, out int element)) return;
            elements.Remove(id);
            members.Remove(id);
            Vacate(element);
        }

        public string Rename(int element, string name)
        {
            if (!InUse(element)) return "no such element";
            string value = (name ?? "").Trim().ToUpperInvariant();
            if (value.Length == 0) return "no name";
            if (value.Length > MaxName) return "name too long";
            names[element] = value;
            return null;
        }

        public string Check(in WingScope scope)
        {
            switch (scope.Kind)
            {
                case ScopeKind.Wing: return null;
                case ScopeKind.Element: return InUse(scope.Element) ? null : "element " + Letter(scope.Element) + " is empty";
                case ScopeKind.Members:
                    if (scope.Members != null)
                        foreach (uint id in scope.Members)
                            if (elements.ContainsKey(id)) return null;
                    return "nobody selected is in the wing";
                default: return "no such scope";
            }
        }

        // Resolve may provision an element for the command. UndoDetach restores
        // membership and callsigns if the requested task cannot be accepted.
        public ScopeTarget Resolve(in WingScope scope)
        {
            selection.Clear();
            formerElements.Clear();
            string refusal = Check(scope);
            if (refusal != null) return new ScopeTarget { Element = -1, Reason = refusal };
            if (scope.Kind == ScopeKind.Wing) return new ScopeTarget { Everyone = true };
            if (scope.Kind == ScopeKind.Element) return new ScopeTarget { Element = scope.Element };

            foreach (uint id in scope.Members)
                if (elements.ContainsKey(id) && !selection.Contains(id)) selection.Add(id);
            if (selection.Count == members.Count) return new ScopeTarget { Everyone = true };

            int source = elements[selection[0]];
            bool sameElement = true;
            foreach (uint id in selection)
                if (elements[id] != source) sameElement = false;
            if (sameElement && counts[source] == selection.Count) return new ScopeTarget { Element = source };

            int free = 1;
            while (free < MaxElements && counts[free] != 0) free++;
            if (free == MaxElements) return new ScopeTarget { Element = -1, Reason = "all four elements are in use" };

            Array.Copy(names, formerNames, MaxElements);
            foreach (uint id in selection)
            {
                formerElements.Add(elements[id]);
                Move(id, free);
            }
            return new ScopeTarget { Element = free, Detached = true, From = source };
        }

        public void UndoDetach()
        {
            if (formerElements.Count == 0) return;
            for (int i = 0; i < formerElements.Count; i++)
                if (elements.ContainsKey(selection[i])) Move(selection[i], formerElements[i]);
            Array.Copy(formerNames, names, MaxElements);
            formerElements.Clear();
        }

        public void Rejoin(uint id)
        {
            if (elements.TryGetValue(id, out int element) && element != 0) Move(id, 0);
        }

        public void Merge(int element)
        {
            if (element <= 0 || !InUse(element)) return;
            foreach (uint id in members)
                if (elements[id] == element) Move(id, 0);
        }

        private void Move(uint id, int destination)
        {
            Vacate(elements[id]);
            elements[id] = destination;
            counts[destination]++;
        }

        private void Vacate(int element)
        {
            counts[element]--;
            if (element != 0 && counts[element] == 0) names[element] = null;
        }
    }
}
