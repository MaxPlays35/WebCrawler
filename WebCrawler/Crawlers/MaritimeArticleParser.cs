using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace WebCrawler.Crawlers;

public static class MaritimeArticleParser
{
    public static (string Header, string About, string Content) Parse(IDocument page)
    {
        var header = page.QuerySelector("h1[itemprop='headline']")?.TextContent
            ?? page.QuerySelector("meta[property='og:title']")?.GetAttribute("content");
        if (string.IsNullOrWhiteSpace(header))
            throw new InvalidOperationException("News headline was not found.");

        var about = page.QuerySelector("meta[property='og:description']")?.GetAttribute("content")
            ?? page.QuerySelector("meta[name='description' i]")?.GetAttribute("content") ?? "";
        var article = page.QuerySelector("[itemprop='articleBody']")
            ?? throw new InvalidOperationException("News article body was not found.");
        var body = ((IElement)article.Clone()).RemoveElements()
            .RemoveElements(".noPrint, .mobile_view_block, .figure, related, br");

        // Korabel also uses plain text inside rows. Keep it and separate adjacent blocks.
        foreach (var block in body.QuerySelectorAll("div, p, li, blockquote, h2, h3, tr, td"))
        {
            block.Before(page.CreateTextNode(" "));
            block.After(page.CreateTextNode(" "));
        }

        var content = Clean(body.TextContent);
        if (content.Length == 0)
            throw new InvalidOperationException("News article content was not found.");

        return (Clean(header), Clean(about), content);
    }

    private static string Clean(string text) => Regex.Replace(text.Trim(), @"\s+", " ");
}
