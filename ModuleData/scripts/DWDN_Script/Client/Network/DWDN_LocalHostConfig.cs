using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DWDN_Script.Client.Network
{
    /// <summary>
    /// Pure configuration parser and file helper for the opt-in client local-host override.
    /// Reads/writes %USERPROFILE%\Documents\Mount and Blade II Bannerlord\Configs\dwdn_local_host.txt.
    /// </summary>
    public static class DWDN_LocalHostConfig
    {
        public static string DefaultConfigFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord",
            "Configs",
            "dwdn_local_host.txt");

        /// <summary>
        /// Parses an IP override string or config file body.
        /// Accepts IPv4/IPv6 addresses (ignoring # comments and whitespace) or "off"/"none"/"disabled"/"0" to disable.
        /// Returns true with normalizedIp when a valid active IP is found; returns false when disabled or invalid.
        /// </summary>
        public static bool TryParseOverrideIp(string rawInput, out string normalizedIp, out bool isExplicitDisable)
        {
            normalizedIp = string.Empty;
            isExplicitDisable = false;

            if (string.IsNullOrWhiteSpace(rawInput))
            {
                isExplicitDisable = true;
                return false;
            }

            string candidate = ExtractFirstToken(rawInput);
            if (string.IsNullOrEmpty(candidate))
            {
                isExplicitDisable = true;
                return false;
            }

            if (IsDisableKeyword(candidate))
            {
                isExplicitDisable = true;
                return false;
            }

            if (string.Equals(candidate, "on", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate, "local", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                normalizedIp = IPAddress.Loopback.ToString();
                return true;
            }

            if (IPAddress.TryParse(candidate, out IPAddress parsed) &&
                (parsed.AddressFamily == AddressFamily.InterNetwork || parsed.AddressFamily == AddressFamily.InterNetworkV6))
            {
                normalizedIp = parsed.ToString();
                return true;
            }

            return false;
        }

        public static string LoadFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return null;

            try
            {
                string content = File.ReadAllText(filePath, Encoding.UTF8);
                return TryParseOverrideIp(content, out string normalizedIp, out _) ? normalizedIp : null;
            }
            catch
            {
                return null;
            }
        }

        public static void SaveToFile(string filePath, string overrideIpOrNull)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return;

            if (string.IsNullOrWhiteSpace(overrideIpOrNull))
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
                return;
            }

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(filePath, overrideIpOrNull.Trim() + Environment.NewLine, new UTF8Encoding(false));
        }

        private static string ExtractFirstToken(string rawInput)
        {
            using (var reader = new StringReader(rawInput))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int commentIdx = line.IndexOf('#');
                    if (commentIdx >= 0)
                        line = line.Substring(0, commentIdx);

                    string trimmed = line.Trim().Trim('\uFEFF');
                    if (!string.IsNullOrEmpty(trimmed))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length > 0)
                            return parts[0].Trim();
                    }
                }
            }
            return string.Empty;
        }

        private static bool IsDisableKeyword(string value)
        {
            return string.Equals(value, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "none", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "disable", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "disabled", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase);
        }
    }
}
