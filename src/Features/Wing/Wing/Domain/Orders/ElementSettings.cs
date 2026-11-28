using BoscaliSummer.Features.Wing.Domain.Ai;
namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal sealed class ElementSettings
    {
        public readonly MemberDoctrines Members = new MemberDoctrines();

        private readonly string[] shapes = new string[ElementRoster.MaxElements];
        private readonly WingDoctrine?[] doctrines = new WingDoctrine?[ElementRoster.MaxElements];

        public string ShapeOf(int e, string wingShape) => e > 0 && shapes[e] != null ? shapes[e] : wingShape;

        public WingDoctrine DoctrineOf(int e, WingDoctrine wing) => e > 0 && doctrines[e].HasValue ? doctrines[e].Value : wing;

        public bool HasDoctrine(int e) => e > 0 && e < doctrines.Length && doctrines[e].HasValue;

        public void SetShape(int e, string id)
        {
            if (e > 0) shapes[e] = id;
        }

        public void SetDoctrine(int e, WingDoctrine d)
        {
            if (e > 0) doctrines[e] = d;
        }

        public void Copy(int from, int to)
        {
            if (to <= 0) return;
            shapes[to] = from > 0 ? shapes[from] : null;
            doctrines[to] = from > 0 ? doctrines[from] : null;
        }

        public void Forget(int e)
        {
            if (e <= 0) return;
            shapes[e] = null;
            doctrines[e] = null;
        }

        public void ForgetEmpty(ElementRoster roster)
        {
            for (int e = 1; e < ElementRoster.MaxElements; e++)
                if (roster.Count(e) == 0) Forget(e);
        }

        public void Clear()
        {
            for (int e = 1; e < ElementRoster.MaxElements; e++) Forget(e);
            Members.Clear();
        }
    }
}
