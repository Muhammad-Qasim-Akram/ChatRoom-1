using System.Globalization;
using System.Text;

namespace ChatRoom.Api.Services;

// Replicates Python/Django's django.utils.text.slugify (allow_unicode = false):
//  - transliterate to ASCII (accents become base letters)
//  - keep [a-z0-9_] , turn spaces/repeated dashes into a single '-'
//  - drop everything else, trim leading/trailing '-'
// Room.slug is generated from the name with this, exactly like RoomSerializer.create.
public static class Slugify
{
    public static string SlugifyString(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";

        // Decompose accented chars, then drop the combining (non-spacing) marks.
        var decomposed = value.Normalize(NormalizationForm.FormKD);
        var ascii = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            ascii.Append(c);
        }

        var lower = ascii.ToString().ToLowerInvariant();

        var result = new StringBuilder(lower.Length);
        var pendingDash = false;
        foreach (var c in lower)
        {
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')
            {
                if (pendingDash && result.Length > 0) result.Append('-');
                pendingDash = false;
                result.Append(c);
            }
            else if (char.IsWhiteSpace(c) || c == '-')
            {
                // collapse runs of separators into a single dash (added lazily)
                if (result.Length > 0) pendingDash = true;
            }
            // any other character is dropped (matches Django removing non-word chars)
        }

        return result.ToString().Trim('-');
    }
}