using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal enum JobKind : byte { Contract, Sortie, StrikePackage }

    internal struct JobRow
    {
        public JobKind Kind;
        public int Id;
        public string Title, Detail, State;

        public string Act;
        public bool ActLive;

        public bool Mine;
        public int Pay;
        public string Currency;

        public bool HasSite;
        public float X, Z;
    }

    internal interface IJobSource
    {
        void CopyJobs(List<JobRow> into);
        void Act(int id);
        void Release(int id);
    }

    internal interface IOperationJobs : IJobSource { }

    internal interface ISupportJobs : IJobSource { }
}
