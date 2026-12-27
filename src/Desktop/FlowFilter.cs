using System;
using System.Collections.Generic;

namespace TraceLens
{
    internal static class FlowFilter
    {
        static bool InCategory(Flow flow, int index)
        {
            switch (index)
            {
                case 0: return true;
                case 1: return flow.Review;
                case 2: return flow.Protocol == "TCP";
                case 3: return flow.Protocol == "UDP";
                case 4: return flow.Repeat > 0;
                case 5: return flow.Reset > 0;
                case 6: return flow.Zero > 0;
                default: return false;
            }
        }

        public static List<Flow> Select(IEnumerable<Flow> flows, int category, string text)
        {
            var results = new List<Flow>();
            var term = text.Trim();
            foreach (var flow in flows)
            {
                if (!InCategory(flow, category)) continue;
                if (term.Length == 0 ||
                    flow.A.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    flow.B.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    flow.Finding.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                    results.Add(flow);
            }
            return results;
        }
    }
}
