using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal sealed class LoadoutTemplateRecord
    {
        public string Id;
        public string AirframeKey;
        public string Name;
        public readonly List<string> MountKeys = new List<string>();

        public LoadoutTemplateRecord()
        {
        }

        public LoadoutTemplateRecord(string id, string airframeKey, string name,
                                     IEnumerable<string> mountKeys)
        {
            Id = id;
            AirframeKey = airframeKey;
            Name = name;
            if (mountKeys != null) MountKeys.AddRange(mountKeys);
        }

        public string KeyAt(int index) =>
            index >= 0 && index < MountKeys.Count ? MountKeys[index] : null;
    }

    internal static class LoadoutTemplateCodec
    {
        private const char RecordSeparator = ';';
        private const char FieldSeparator = '|';
        private const char KeySeparator = ',';

        private const int FieldCount = 4;

        public static string Encode(IEnumerable<LoadoutTemplateRecord> records)
        {
            if (records == null) return "";

            var sb = new StringBuilder();
            foreach (LoadoutTemplateRecord record in records)
            {
                if (record == null) continue;

                if (string.IsNullOrEmpty(record.Id) || string.IsNullOrEmpty(record.AirframeKey))
                    continue;

                if (sb.Length > 0) sb.Append(RecordSeparator);
                sb.Append(Escape(record.AirframeKey)).Append(FieldSeparator);
                sb.Append(Escape(record.Id)).Append(FieldSeparator);
                sb.Append(Escape(record.Name ?? "")).Append(FieldSeparator);

                for (int i = 0; i < record.MountKeys.Count; i++)
                {
                    if (i > 0) sb.Append(KeySeparator);
                    sb.Append(Escape(record.MountKeys[i] ?? ""));
                }
            }
            return sb.ToString();
        }

        public static List<LoadoutTemplateRecord> Decode(string encoded)
        {
            var records = new List<LoadoutTemplateRecord>();
            if (string.IsNullOrEmpty(encoded)) return records;

            string[] chunks = encoded.Split(RecordSeparator);
            for (int i = 0; i < chunks.Length; i++)
            {
                LoadoutTemplateRecord record = DecodeRecord(chunks[i]);
                if (record != null) records.Add(record);
            }
            return records;
        }

        private static LoadoutTemplateRecord DecodeRecord(string chunk)
        {
            if (string.IsNullOrEmpty(chunk)) return null;

            string[] fields = chunk.Split(new[] { FieldSeparator }, FieldCount);
            if (fields.Length != FieldCount) return null;

            string airframe = Unescape(fields[0]);
            string id = Unescape(fields[1]);
            if (string.IsNullOrEmpty(airframe) || string.IsNullOrEmpty(id)) return null;

            var record = new LoadoutTemplateRecord
            {
                AirframeKey = airframe,
                Id = id,
                Name = Unescape(fields[2]),
            };

            if (fields[3].Length > 0)
            {
                string[] keys = fields[3].Split(KeySeparator);
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = Unescape(keys[i]);
                    record.MountKeys.Add(key.Length == 0 ? null : key);
                }
            }

            return record;
        }

        internal static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";

            if (value.IndexOf('%') < 0 &&
                value.IndexOf(RecordSeparator) < 0 &&
                value.IndexOf(FieldSeparator) < 0 &&
                value.IndexOf(KeySeparator) < 0)
                return value;

            return value
                .Replace("%", "%25")
                .Replace(";", "%3B")
                .Replace("|", "%7C")
                .Replace(",", "%2C");
        }

        internal static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.IndexOf('%') < 0) return value;

            return value
                .Replace("%2C", ",")
                .Replace("%7C", "|")
                .Replace("%3B", ";")
                .Replace("%25", "%");
        }
    }
}
