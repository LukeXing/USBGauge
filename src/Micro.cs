using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace USBGauge
{
    internal static class Micro
    {
        // Work Louder Input logs a device.status response roughly once a minute.
        // It has no serial number. Only query for one currently present Micro.
        internal static Battery Read(int vid, int pid, string instanceId)
        {
            if (vid != 0x303A || pid != 0x8360 || string.IsNullOrEmpty(instanceId)) return null;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(root)) return null;
            string path = Path.Combine(root, "input", "logs", "main.log");
            try
            {
                // Do not lock the log, interfere with rotation, or load the full history.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    long end = file.Length;
                    int size = (int)Math.Min(end, 65536);
                    file.Position = end - size;
                    using (var reader = new BinaryReader(file))
                        return ParseTail(Encoding.UTF8.GetString(reader.ReadBytes(size)), DateTime.Now);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal static Battery ParseTail(string tail, DateTime now)
        {
            string[] lines = tail.Split('\n');
            for (int i = lines.Length - 1; i >= 0; --i)
            {
                string line = lines[i];
                if (!line.Contains("|wl_device_comm|") || !line.StartsWith("[", StringComparison.Ordinal))
                    continue;
                if (line.Contains("Disconnecting serial device") || line.Contains("device is not connected"))
                    return null;
                if (!line.Contains("response: {\"result\":{") || !line.Contains("\"method\":\"device.status\""))
                    continue;

                DateTime stamp;
                if (!DateTime.TryParseExact(line.Substring(1, 23), "yyyy-MM-dd HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp) ||
                    now < stamp || (now - stamp).TotalMinutes > 2) return null;

                var level = Regex.Match(line, @"""battery"":([0-9]{1,3})[,}]");
                if (!level.Success) return null;
                int percent = int.Parse(level.Groups[1].Value, CultureInfo.InvariantCulture);
                if (percent > 100) return null;
                var charge = Regex.Match(line, @"""is_charging"":(true|false)[,}]");
                bool? charging = charge.Success ? (bool?)(charge.Groups[1].Value == "true") : null;
                return new Battery(percent, charging, "Work Louder Input");
            }
            return null;
        }
    }
}
