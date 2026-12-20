namespace WebCrawler.Crawlers;

public static class UrlNormalizer
{
    public static string Normalize(string url)
    {
        if (!TryNormalize(url, out var normalized))
            throw new ArgumentException("Expected an absolute HTTP or HTTPS URL.", nameof(url));
        return normalized;
    }

    public static bool TryNormalize(string url, out string normalized)
    {
        normalized = string.Empty;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp &&
             uri.Scheme != Uri.UriSchemeHttps))
            return false;

        var builder = new UriBuilder(uri)
        {
            Host = uri.Host.ToLowerInvariant(),
            Fragment = string.Empty,
            Port = uri.IsDefaultPort ? -1 : uri.Port
        };

        normalized = builder.Uri.AbsoluteUri;
        return true;
    }
}
