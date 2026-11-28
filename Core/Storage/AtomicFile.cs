using System;
using System.IO;

namespace BoscaliSummer.Core.Storage
{
    internal static class AtomicFile
    {
        public static bool WriteAllText(string path, string text, out string error)
        {
            error = null;
            string tmp = path + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(tmp, text ?? "");
                if (!File.Exists(path)) File.Move(tmp, path);

                else File.Replace(tmp, path, null);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                }
                return false;
            }
        }
    }
}
