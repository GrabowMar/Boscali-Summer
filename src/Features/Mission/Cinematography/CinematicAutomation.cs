using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cinematography.Runtime;

namespace BoscaliSummer.Features.Cinematography
{
    public static class CinematicAutomation
    {
        public static Dictionary<string,object> Step(Dictionary<string,object> args)
        {
            var director=CinematicDirector.Active;
            if(ReferenceEquals(director,null))
                return new Dictionary<string,object> { ["ok"]=false,["error"]="No shot camera: it exists only in a mission, in a windowed (not batch) game" };
            try { return director.Command(args ?? new Dictionary<string,object>()); }
            catch(Exception e) { return new Dictionary<string,object> { ["ok"]=false,["error"]="Command failed: "+e.GetType().Name+": "+e.Message }; }
        }
    }
}
