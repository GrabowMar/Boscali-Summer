using System.IO;
using System.Reflection;

namespace BoscaliSummer.Core.Util
{
    internal static class EmbeddedResources
    {
        internal static byte[] ReadAll(Assembly assembly, string name, int maxBytes)
        {
            using (Stream stream = assembly.GetManifestResourceStream(name)) return ReadAll(stream, maxBytes);
        }

        internal static byte[] ReadAll(Stream stream, int maxBytes)
        {
            if (stream == null || stream.Length <= 0 || stream.Length > maxBytes) return null;
            var data = new byte[(int)stream.Length];
            int read = 0;
            while (read < data.Length)
            {
                int count = stream.Read(data, read, data.Length - read);
                if (count <= 0) return null;
                read += count;
            }
            return data;
        }
    }
}
