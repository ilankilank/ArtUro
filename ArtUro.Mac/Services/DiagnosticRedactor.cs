using System.Text.RegularExpressions;

namespace AtelierIndexDesktop.Services;

internal static partial class DiagnosticRedactor
{
    [GeneratedRegex(@"(?i)((?:api[_-]?key|wskey|access[_-]?token|client[_-]?secret|password|authorization|token)\s*[=:]\s*)([^\s&\""'<>]+)")]
    private static partial Regex Credentials();
    [GeneratedRegex(@"(?i)(Bearer\s+)[a-z0-9._~+/=-]+")]
    private static partial Regex Bearer();
    internal static string Redact(string value) => Credentials().Replace(Bearer().Replace(value, "$1[omesso]"), "$1[omesso]");
}
