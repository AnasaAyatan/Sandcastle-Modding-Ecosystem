using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Runtime;

// Narrow parser for Steam's text ACF format. Never follows paths supplied by the manifest.
internal static class SteamManifest
{
    internal static string ReadBuild(string text, string installName)
    {
        var parser = new Parser(text);
        if (!string.Equals(parser.Quoted(), "AppState", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected Steam AppState.");
        var entries = parser.Object(0);
        parser.End();
        string Require(string key) => entries.TryGetValue(key, out var value) && value is string s
            ? s : throw new InvalidDataException($"Missing Steam field {key}.");
        if (Require("appid") != "3216520" ||
            !string.Equals(Require("installdir"), installName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Steam app or install folder mismatch.");
        if (Require("StateFlags") != "4")
            throw new InvalidDataException("Steam does not report fully installed state (4).");
        var build = Require("buildid");
        if (!Regex.IsMatch(build, @"\A[1-9][0-9]{0,19}\z", RegexOptions.CultureInvariant))
            throw new InvalidDataException("Invalid Steam build ID.");
        if (entries.ContainsKey("TargetBuildID"))
        {
            var target = Require("TargetBuildID");
            if (target != "0" && target != build) throw new InvalidDataException("Steam target build differs.");
        }
        foreach (var (total, completed) in new[] { ("BytesToDownload", "BytesDownloaded"), ("BytesToStage", "BytesStaged") })
        {
            if (!entries.ContainsKey(total) && !entries.ContainsKey(completed)) continue;
            if (!ulong.TryParse(Require(total), NumberStyles.None, CultureInfo.InvariantCulture, out var a) ||
                !ulong.TryParse(Require(completed), NumberStyles.None, CultureInfo.InvariantCulture, out var b) || a != b)
                throw new InvalidDataException("Steam download or staging is incomplete.");
        }
        return build;
    }

    private sealed class Parser
    {
        private readonly string _text;
        private int _pos;
        private int _count;
        internal Parser(string text) => _text = text.TrimStart('\uFEFF');
        private void Space()
        {
            while (_pos < _text.Length)
            {
                if (char.IsWhiteSpace(_text[_pos])) { _pos++; continue; }
                if (_text[_pos] == '/' && _pos + 1 < _text.Length && _text[_pos + 1] == '/')
                {
                    while (_pos < _text.Length && _text[_pos] != '\n') _pos++;
                    continue;
                }
                break;
            }
        }
        private bool Take(char c)
        {
            Space();
            if (_pos >= _text.Length || _text[_pos] != c) return false;
            _pos++; return true;
        }
        internal string Quoted()
        {
            if (!Take('"')) throw new InvalidDataException("Expected quoted Steam field.");
            var value = new StringBuilder();
            while (_pos < _text.Length)
            {
                var c = _text[_pos++];
                if (c == '"') return value.ToString();
                if (c == '\\')
                {
                    if (_pos == _text.Length) break;
                    c = _text[_pos++];
                    if (c != '\\' && c != '"') throw new InvalidDataException("Unsupported Steam escape.");
                }
                if (char.IsControl(c) || value.Length >= 16384) throw new InvalidDataException("Invalid Steam field.");
                value.Append(c);
            }
            throw new InvalidDataException("Unterminated Steam field.");
        }
        internal Dictionary<string, object> Object(int depth)
        {
            if (depth > 16 || !Take('{')) throw new InvalidDataException("Invalid Steam object.");
            var fields = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (!Take('}'))
            {
                if (++_count > 10000) throw new InvalidDataException("Steam field limit exceeded.");
                var key = Quoted();
                Space();
                object value = _pos < _text.Length && _text[_pos] == '{' ? Object(depth + 1) : Quoted();
                if (!fields.TryAdd(key, value)) throw new InvalidDataException("Duplicate Steam field.");
            }
            return fields;
        }
        internal void End()
        {
            Space();
            if (_pos != _text.Length) throw new InvalidDataException("Unexpected trailing Steam data.");
        }
    }
}
