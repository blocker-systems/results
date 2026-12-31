using System.Globalization;
using System.Text;

namespace BlockerSystems.Results.Common;

/// <summary>Describes one actionable issue in a local validation problem.</summary>
public sealed class ProblemErrorDetail
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Gets the location in the public JSON request body, if the issue has one.</summary>
    public string? Pointer { get; }

    /// <summary>Gets the human-readable field label (or an issue label for a request-wide error).</summary>
    public string Title { get; }

    /// <summary>Gets the stable, application-defined identifier for this issue.</summary>
    public string Code { get; }

    /// <summary>Gets the public, actionable description of this issue.</summary>
    public string Detail { get; }

    /// <summary>Creates an issue, optionally with an RFC 6901 URI-fragment pointer supplied by the caller.</summary>
    public ProblemErrorDetail(string code, string title, string detail, string? pointer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        if (pointer is not null && !IsPointer(pointer))
            throw new ArgumentException("Supply a JSON Pointer in URI-fragment form, for example '#/items/0/quantity'.",
                nameof(pointer));

        Pointer = pointer;
        Title = title;
        Code = code;
        Detail = detail;
    }

    private static bool IsPointer(string pointer)
    {
        if (!pointer.StartsWith('#'))
            return false;

        var bytes = new byte[pointer.Length - 1];
        var length = 0;
        for (var i = 1; i < pointer.Length; i++)
        {
            var character = pointer[i];
            if (character == '%')
            {
                if (pointer.Length - i < 3 || !byte.TryParse(pointer.AsSpan(i + 1, 2),
                        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[length]))
                    return false;
                i += 2;
            }
            else if (char.IsAsciiLetterOrDigit(character) || "-._~!$&'()*+,;=:@/?".Contains(character))
            {
                bytes[length] = (byte)character;
            }
            else
            {
                return false;
            }
            length++;
        }

        if (length > 0 && bytes[0] != '/')
            return false;

        for (var i = 0; i < length; i++)
        {
            if (bytes[i] == '~' && (++i == length || bytes[i] is not ((byte)'0' or (byte)'1')))
                return false;
        }

        try
        {
            StrictUtf8.GetCharCount(bytes.AsSpan(0, length));
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
