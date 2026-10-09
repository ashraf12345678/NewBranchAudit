namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02: the call / WhatsApp / email hrefs for a contact (branch manager on «مراقبة الفروع»
/// and the branch profile page). One place for how a stored phone number becomes a link, so the
/// pages can't disagree. Returns null when there's nothing usable to link to.
/// </summary>
public static class PhoneLinks
{
    /// <summary>Digits only, keeping a leading "+" — what a tel: link needs.</summary>
    private static string Clean(string phone)
    {
        var trimmed = phone.Trim();
        return new string(trimmed.Where((c, i) => char.IsAsciiDigit(c) || (c == '+' && i == 0)).ToArray());
    }

    public static string? Tel(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;
        var cleaned = Clean(phone);
        return cleaned.Any(char.IsAsciiDigit) ? "tel:" + cleaned : null;
    }

    /// <summary>
    /// wa.me needs the full international number without "+" or leading zeros. Numbers are stored
    /// as typed; a local Egyptian mobile (01xxxxxxxxx, 11 digits) gets the 20 country code, "00…"
    /// becomes international. Anything else is used as-is.
    /// </summary>
    public static string? WhatsApp(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;
        var digits = Clean(phone).TrimStart('+');
        if (digits.StartsWith("00"))
            digits = digits[2..];
        else if (digits.Length == 11 && digits.StartsWith("01"))
            digits = "2" + digits;
        return digits.Length >= 8 ? "https://wa.me/" + digits : null;
    }

    /// <summary>2026-10-02: wa.me link with a prefilled message (Employees onboarding panel). Null when the phone isn't usable.</summary>
    public static string? WhatsApp(string? phone, string text)
    {
        var link = WhatsApp(phone);
        return link is null ? null : link + "?text=" + Uri.EscapeDataString(text);
    }

    public static string? Mail(string? email) =>
        string.IsNullOrWhiteSpace(email) || !email.Contains('@') ? null : "mailto:" + email.Trim();
}
