using System.Text.RegularExpressions;

namespace Halex.Core;

/// <summary>Strips credentials/PII from text before it reaches a log sink or export (SECURITY §6). Idempotent.</summary>
public static partial class Redactor
{
    [GeneratedRegex(@"_\|WARNING:-DO-NOT-SHARE-THIS[^\s""';,]*")] private static partial Regex Cookie();
    [GeneratedRegex(@"(?i)(gameinfo[:=])[^+\s&""]+")] private static partial Regex Ticket();
    [GeneratedRegex(@"(?i)(\s-t\s+)[^\s""]+")] private static partial Regex TicketArg();
    [GeneratedRegex(@"(?i)(browsertrackerid[:=])\d+")] private static partial Regex Tracker();
    [GeneratedRegex(@"(?i)(placelauncherurl[:=])[^+\s""]+")] private static partial Regex LauncherUrl();
    [GeneratedRegex(@"(?i)(accessCode|linkCode|code)=[^&\s""]+")] private static partial Regex Codes();
    [GeneratedRegex(@"(?i)\b(Authorization|Cookie|Set-Cookie):\s*[^\r\n]+")] private static partial Regex Headers();
    [GeneratedRegex(@"\b(gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b")] private static partial Regex GhToken();
    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b")] private static partial Regex Ipv4();

    public static string Scrub(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        s = Cookie().Replace(s, "<redacted:cookie>");
        s = Ticket().Replace(s, "$1<redacted:ticket>");
        s = TicketArg().Replace(s, "$1<redacted:ticket>");
        s = Tracker().Replace(s, "$1<redacted:id>");
        s = LauncherUrl().Replace(s, "$1<redacted:url>");
        s = Codes().Replace(s, "$1=<redacted:code>");
        s = Headers().Replace(s, "$1: <redacted>");
        s = GhToken().Replace(s, "<redacted:token>");
        s = Ipv4().Replace(s, m => IsLocal(m.Value) ? m.Value : "<redacted:ip>");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) s = s.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    private static bool IsLocal(string ip) =>
        ip.StartsWith("127.") || ip.StartsWith("10.") || ip.StartsWith("192.168.") || ip == "0.0.0.0" ||
        (ip.StartsWith("172.") && int.TryParse(ip.AsSpan(4, ip.IndexOf('.', 4) - 4), out var o) && o is >= 16 and <= 31);
}
