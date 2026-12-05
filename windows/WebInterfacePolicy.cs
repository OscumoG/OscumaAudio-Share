namespace OscumaAudioShare;

// This policy is independent from WebView2 so the trust boundary can be tested
// on every CI host. The application never exposes its native bridge remotely.
internal static class WebInterfacePolicy
{
    public static bool TrustedDocument(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        TrustedOrigin(uri) && uri.AbsolutePath is "/" or "/index.html";

    public static bool TrustedResource(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && TrustedOrigin(uri);

    private static bool TrustedOrigin(Uri uri) => uri.Scheme == "https" && uri.Host == "oscuma.local" &&
        uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo);
}
