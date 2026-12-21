using System.Runtime.CompilerServices;
using System.Xml;

namespace WebCrawler.Crawlers;

public sealed class SitemapReader(HttpClient http, ILogger<SitemapReader> logger)
{
    private readonly record struct Entry(string Location, DateTimeOffset? LastModified);

    public IAsyncEnumerable<string> ReadIndexAsync(string indexUrl) =>
        ReadEntriesAsync(indexUrl, "sitemap")
            .Select(entry => entry.Location)
            .Where(location => Uri.TryCreate(location, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https");

    public IAsyncEnumerable<JobData> ReadAsync(string sitemapUrl, string source) =>
        ReadEntriesAsync(sitemapUrl, "url").Select(entry => new JobData
        {
            Url = entry.Location,
            Source = source,
            SitemapUrl = sitemapUrl,
            LastModified = entry.LastModified
        });

    private async IAsyncEnumerable<Entry> ReadEntriesAsync(string url, string element,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        // A broken map must not stop the other sources or the article workers.
        await using var entries = DownloadAsync(url, element, token).GetAsyncEnumerator();
        while (true)
        {
            try
            {
                if (!await entries.MoveNextAsync())
                    yield break;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or XmlException
                                       or OperationCanceledException or ObjectDisposedException)
            {
                token.ThrowIfCancellationRequested();
                logger.LogError(ex, "Unable to finish reading {Sitemap}. Will retry on the next pass", url);
                yield break;
            }

            yield return entries.Current;
        }
    }

    private async IAsyncEnumerable<Entry> DownloadAsync(string url, string element,
        [EnumeratorCancellation] CancellationToken token)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        // XmlReader.ReadAsync has no cancellation token. Close the response to interrupt a blocked read.
        using var registration = token.Register(stream.Dispose);
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        });

        await xml.MoveToContentAsync();
        var ns = xml.NamespaceURI;
        while (await xml.ReadAsync())
        {
            token.ThrowIfCancellationRequested();
            if (xml.Depth != 1 || xml.NodeType != XmlNodeType.Element || xml.LocalName != element
                || xml.NamespaceURI != ns || xml.IsEmptyElement)
                continue;

            string? location = null;
            DateTimeOffset? lastModified = null;
            await xml.ReadAsync();
            // Both SkipAsync and ReadElementContentAsStringAsync advance to the next sibling.
            while (xml.Depth > 1)
            {
                token.ThrowIfCancellationRequested();
                if (xml.NodeType != XmlNodeType.Element || xml.NamespaceURI != ns)
                    await xml.SkipAsync();
                else if (xml.LocalName == "loc")
                    location = (await xml.ReadElementContentAsStringAsync()).Trim();
                else if (xml.LocalName == "lastmod")
                    lastModified = DateTimeOffset.TryParse(await xml.ReadElementContentAsStringAsync(), out var date)
                        ? date : null;
                else
                    await xml.SkipAsync();
            }

            if (!string.IsNullOrEmpty(location))
                yield return new Entry(location, lastModified);
        }
    }
}
