using System.Runtime.CompilerServices;
using System.Text;

namespace CloudPrint;

internal static class Guard
{
    internal static bool IsBearerToken(string value)
    {
        var token = value.AsSpan().TrimEnd('=');
        return !token.IsEmpty && !token.ContainsAnyExcept(
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~+/");
    }

    internal static string Origin(Uri value, [CallerArgumentExpression(nameof(value))] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(value, name);
        // Uri normalizes dot segments and empty user information before exposing its components.
        if (!value.IsAbsoluteUri || value.Scheme != Uri.UriSchemeHttps || !value.IsWellFormedOriginalString() ||
            value.PathAndQuery != "/" || value.Fragment.Length != 0 ||
            value.OriginalString.AsSpan("https://".Length).TrimEnd('/').ContainsAny('/', '@'))
            throw new ArgumentException("Expected an HTTPS origin without a path, credentials, query or fragment.", name);
        return value.GetLeftPart(UriPartial.Authority);
    }

    internal static Guid Id(Guid value, [CallerArgumentExpression(nameof(value))] string? name = null) =>
        value != Guid.Empty ? value : throw new ArgumentException("A nonempty ID is required.", name);

    internal static string Text(string value, int max, [CallerArgumentExpression(nameof(value))] string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (value.EnumerateRunes().Count() > max || value.Any(c => c is < ' ' or (char)127))
            throw new ArgumentException($"Expected up to {max} characters without control characters.", name);
        return value;
    }

    internal static string Key(string value, int max)
    {
        if (string.IsNullOrEmpty(value) || value.Length > max || value.Any(c => c is < '!' or > '~'))
            throw new ArgumentException($"Use 1–{max} visible ASCII characters without spaces.", "idempotencyKey");
        return value;
    }

    internal static string Filename(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, "filename");
        if (Encoding.UTF8.GetByteCount(value) > 255)
            throw new ArgumentException("Filename must fit in 255 UTF-8 bytes.", "filename");
        if (value is "." or ".." || value.IndexOfAny(['/', '\\', '"']) >= 0 || value.Any(char.IsControl))
            throw new ArgumentException("Use a filename without path separators, quotes or control characters.", "filename");
        return value;
    }

    internal static string Page(int limit, string? cursor)
    {
        if (limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (cursor != null)
            ArgumentException.ThrowIfNullOrWhiteSpace(cursor);
        return $"?limit={limit}" + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
    }
}
