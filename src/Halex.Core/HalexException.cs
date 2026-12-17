namespace Halex.Core;

/// <summary>Stable error codes (HLX-AREA-NNN) so users and logs can reference failures.</summary>
public class HalexException(string code, string message, Exception? inner = null) : Exception($"{code}: {message}", inner)
{
    public string Code { get; } = code;
}
public sealed class ManifestFormatException(string m) : HalexException("HLX-MAN-001", m);
public sealed class UnknownPackageException(string name) : HalexException("HLX-PKG-001", $"unknown package '{name}' (refusing to guess a destination)");
public sealed class ExtractionException(string m) : HalexException("HLX-EXT-001", m);
public sealed class UriException(string m) : HalexException("HLX-URI-001", m);
public sealed class DownloadException(string code, string m, Exception? inner = null) : HalexException(code, m, inner);
