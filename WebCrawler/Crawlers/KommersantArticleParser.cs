using AngleSharp.Dom;

namespace WebCrawler.Crawlers;

public static class KommersantArticleParser
{
    public static (string Header, string About, string Content) Parse(IDocument page)
    {
        var header = page.QuerySelector(".doc-title-block__title")?.TextContent.Trim()
            ?? page.QuerySelector("meta[property='og:title']")?.GetAttribute("content")?.Trim();
        if (string.IsNullOrWhiteSpace(header))
            throw new InvalidOperationException("Kommersant article title was not found.");

        var about = page.QuerySelector(".doc-subtitle")?.TextContent.Trim()
            ?? page.QuerySelector("meta[name='description']")?.GetAttribute("content")?.Trim() ?? "";
        var article = page.QuerySelector(".article_text_wrapper")
            ?? throw new InvalidOperationException("Kommersant article body was not found.");
        var body = ((IElement)article.Clone()).RemoveElements();
        var paragraphs = body.QuerySelectorAll(".doc-text-block__paragraph, .highlighted-text-block__text")
            .Select(p => p.TextContent.Trim())
            .Where(text => text.Length > 0);
        var content = string.Join(" ", paragraphs);
        if (content.Length == 0)
            throw new InvalidOperationException("Kommersant article content was not found.");

        return (header, about, content);
    }
}
