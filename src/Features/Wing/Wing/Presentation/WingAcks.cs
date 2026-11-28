using System;

using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Runtime;
using System.Text;


namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingAcks
    {
        public static readonly AckFeed Feed = new AckFeed();

        public static void Push(WingOrder o, OrderResult r)
        {
            if (o == null || o.Source != OrderSource.Player) return;
            string what = r.Accepted && !string.IsNullOrEmpty(r.Ack) ? r.Ack : LogRows.Words(o.Kind.ToString()).ToUpperInvariant();
            Feed.Push(Time.unscaledTime, Who(o.Scope), what, r.Accepted, r.Accepted ? null : r.Reason);
        }

        private static string Who(WingScope s)
        {
            int first = 0, count = s.Members?.Length ?? 0;
            WingService w = WingService.Instance;
            if (s.Kind == ScopeKind.Members && count > 0 && w != null)
                foreach (WingMember m in w.Members)
                    if ((object)m.Aircraft != null && Array.IndexOf(s.Members, m.Aircraft.persistentID.Id) >= 0)
                    {
                        first = first == 0 ? m.Number : Math.Min(first, m.Number);
                    }
            return AckWords.Who((byte)s.Kind, s.Element, first, count);
        }
    }

    internal static class LogRows
    {
        internal static string Words(string pascal)
        {
            var sb = new StringBuilder(pascal.Length + 4);
            for (int i = 0; i < pascal.Length; i++)
            {
                char c = pascal[i];
                if (char.IsUpper(c) && i > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
