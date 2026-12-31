namespace PropertyManagement.Services;

/// <summary>Providers charge for each part of a text message, so a sender sees the number before sending.</summary>
public static class SmsLength
{
    /// <summary>The GSM 03.38 alphabet. Any other character makes the whole message use a shorter encoding.</summary>
    private const string Basic =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";

    /// <summary>These take the room of two characters.</summary>
    private const string Extended = "^{}\\[~]|€\f";

    public static int Parts(string text)
    {
        var isBasic = text.All(character => Basic.Contains(character) || Extended.Contains(character));
        var length = isBasic ? text.Length + text.Count(Extended.Contains) : text.Length;
        var (alone, each) = isBasic ? (160, 153) : (70, 67);
        return length <= alone ? 1 : (length + each - 1) / each;
    }
}
