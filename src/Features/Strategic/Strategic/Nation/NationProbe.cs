using System.Collections.Generic;
using BoscaliSummer.Features.Strategic.Nation.Runtime;

namespace BoscaliSummer.Features.Strategic.Nation
{
    internal static class NationProbe
    {
        public static Dictionary<string, object> Read(Dictionary<string, object> args) => NationService.Probe(args);
    }
}
